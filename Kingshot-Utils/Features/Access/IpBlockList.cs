using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Access;

public sealed record IpBlock(int Id, string Network, string? Reason, DateTime CreatedUtc, long? CreatedByUserId, DateTime? ExpiresUtc);

public enum IpBlockError
{
    None,
    Invalid,
    Loopback,
    OwnAddress,
    Duplicate,
    ReasonTooLong,
    ExpiryInPast,
}

/// <summary>
/// The blocked IP addresses and ranges, kept in memory for the per-request check and reloaded from MySQL after every
/// change. Loopback is never blocked (it is how the site reaches itself and how a local proxy connects).
/// </summary>
public sealed class IpBlockList(IMySqlDb db, TimeProvider time)
{
    public const int MaxReason = 200;

    private volatile IReadOnlyList<(IPNetwork Net, DateTime? Expires)> _nets = [];
    private volatile bool _loaded;
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    /// <summary>After a failed load the list is not queried again for this long; requests in that window get through.</summary>
    public static readonly TimeSpan LoadRetryAfterFailure = TimeSpan.FromSeconds(5);

    private readonly FailureMemory _loadFailures = new(time, LoadRetryAfterFailure);

    /// <summary>Parses "203.0.113.7", "2001:db8::1", "203.0.113.0/24" or "2001:db8::/48" into a canonical network.</summary>
    public static bool TryParse(string? text, out IPNetwork network)
    {
        network = default;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 50)
            return false;
        if (text.Contains('/'))
            return IPNetwork.TryParse(text, out network) || TryLoose(text, out network);
        if (!IPAddress.TryParse(text, out var ip))
            return false;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        network = new IPNetwork(ip, ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128);
        return true;
    }

    /// <summary>"203.0.113.7/24" (host bits set) means the range around it.</summary>
    private static bool TryLoose(string text, out IPNetwork network)
    {
        network = default;
        var parts = text.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var ip) || !int.TryParse(parts[1], out var prefix))
            return false;
        var bits = ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
        if (prefix < 0 || prefix > bits)
            return false;
        var bytes = ip.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
        {
            var keep = Math.Clamp(prefix - i * 8, 0, 8);
            bytes[i] &= (byte)(0xFF << (8 - keep));
        }

        network = new IPNetwork(new IPAddress(bytes), prefix);
        return true;
    }

    /// <summary>
    /// Loads the list when it is not loaded yet. Returns false, without querying, while a recent load failure says not to
    /// try again: the check runs under the load gate, so requests queued behind a failing load do not each retry it.
    /// A failing load is remembered and rethrown to its caller.
    /// </summary>
    public async Task<bool> TryEnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_loaded)
            return true;
        await _loadGate.WaitAsync(ct);
        try
        {
            if (_loaded)
                return true;
            if (_loadFailures.IsRecent)
                return false;
            try
            {
                await ReloadAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _loadFailures.Remember(ex);
                throw;
            }

            _loadFailures.Clear();
            return true;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        var rows = await ListAsync(ct);
        _nets = rows.Select(r => TryParse(r.Network, out var n) ? (n, r.ExpiresUtc) : ((IPNetwork, DateTime?)?)null)
            .Where(x => x is not null)
            .Select(x => x!.Value)
            .ToList();
        _loaded = true;
    }

    /// <summary>Whether <paramref name="ip"/> is inside an unexpired block. Needs <see cref="EnsureLoadedAsync"/> first.</summary>
    public bool IsBlocked(IPAddress? ip)
    {
        if (ip is null || IPAddress.IsLoopback(ip))
            return false;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var (net, expires) in _nets)
        {
            if ((expires is null || expires > now) && net.BaseAddress.AddressFamily == ip.AddressFamily && net.Contains(ip))
                return true;
        }

        return false;
    }

    public async Task<IReadOnlyList<IpBlock>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, network AS Network, reason AS Reason, created_utc AS CreatedUtc, created_by_user_id AS CreatedByUserId, "
                + "expires_utc AS ExpiresUtc FROM ip_blocks ORDER BY created_utc DESC, id DESC",
            ct: ct
        );
        return rows.Select(r => new IpBlock(
                r.Id,
                r.Network,
                r.Reason,
                DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc),
                r.CreatedByUserId,
                r.ExpiresUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null
            ))
            .ToList();
    }

    /// <summary>Adds a block, refusing loopback, a range holding <paramref name="requesterIp"/> (no locking yourself out), and duplicates.</summary>
    public async Task<IpBlockError> AddAsync(
        string? text,
        string? reason,
        DateTime? expiresUtc,
        long? byUserId,
        IPAddress? requesterIp,
        CancellationToken ct = default
    )
    {
        if (!TryParse(text, out var net))
            return IpBlockError.Invalid;
        if (net.Contains(IPAddress.Loopback) || net.Contains(IPAddress.IPv6Loopback))
            return IpBlockError.Loopback;
        if (requesterIp is not null)
        {
            var mine = requesterIp.IsIPv4MappedToIPv6 ? requesterIp.MapToIPv4() : requesterIp;
            if (!IPAddress.IsLoopback(mine) && net.BaseAddress.AddressFamily == mine.AddressFamily && net.Contains(mine))
                return IpBlockError.OwnAddress;
        }

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is { Length: > MaxReason })
            return IpBlockError.ReasonTooLong;
        var now = time.GetUtcNow().UtcDateTime;
        if (expiresUtc is { } exp && exp <= now)
            return IpBlockError.ExpiryInPast;

        var canonical = net.ToString();
        var exists = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ip_blocks WHERE network = @canonical", new { canonical }, ct);
        if (exists > 0)
            return IpBlockError.Duplicate;

        await db.ExecuteAsync(
            "INSERT INTO ip_blocks (network, reason, created_utc, created_by_user_id, expires_utc) VALUES (@canonical, @reason, @now, @byUserId, @expiresUtc)",
            new
            {
                canonical,
                reason,
                now,
                byUserId,
                expiresUtc,
            },
            ct
        );
        await ReloadAsync(ct);
        return IpBlockError.None;
    }

    public async Task<bool> RemoveAsync(int id, CancellationToken ct = default)
    {
        var removed = await db.ExecuteAsync("DELETE FROM ip_blocks WHERE id = @id", new { id }, ct) > 0;
        await ReloadAsync(ct);
        return removed;
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public string Network { get; set; } = "";
        public string? Reason { get; set; }
        public DateTime CreatedUtc { get; set; }
        public long? CreatedByUserId { get; set; }
        public DateTime? ExpiresUtc { get; set; }
    }
}

/// <summary>Answers a blocked client with a bare 403 page (in English and Arabic, or the owner's own message).</summary>
public sealed class IpBlockMiddleware(
    RequestDelegate next,
    IpBlockList blocks,
    ISiteSettingsService settings,
    ILogger<IpBlockMiddleware> logger
)
{
    public const string DefaultMessage = "Access from your network has been blocked.";
    public const string DefaultMessageAr = "تم حظر الوصول من شبكتك.";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!await TryEnsureLoadedAsync(context.RequestAborted))
        {
            await next(context);
            return;
        }

        if (!blocks.IsBlocked(ClientIp.Address(context)))
        {
            await next(context);
            return;
        }

        var custom = (await settings.GetAsync(context.RequestAborted)).IpBlockMessage;
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(BlockedPage.Render(custom), context.RequestAborted);
    }

    /// <summary>
    /// False when the list is not loaded: the request is let through. A failed load is logged once per retry window, by the
    /// request that made the attempt; requests that skip the attempt during the window log nothing.
    /// </summary>
    private async Task<bool> TryEnsureLoadedAsync(CancellationToken ct)
    {
        try
        {
            return await blocks.TryEnsureLoadedAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "IP block list unavailable; letting requests through until it loads");
            return false;
        }
    }
}
