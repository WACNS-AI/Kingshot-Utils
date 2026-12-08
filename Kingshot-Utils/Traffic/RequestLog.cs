using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Traffic;

public sealed record RequestLogEntry(
    DateTime Utc,
    string Method,
    string Path,
    string? Query,
    int Status,
    int DurationMs,
    string? Ip,
    string? Country,
    string? Region,
    string? City,
    string? UserAgent,
    string Device,
    string? Os,
    string? Browser,
    bool IsBot,
    bool IsStatic,
    long? UserId,
    bool IsOwner,
    string? Referer,
    string? TraceId = null,
    string? Route = null
);

/// <summary>
/// Times every request and hands a <see cref="RequestLogEntry"/> to <see cref="RequestLogWriter"/> once the response is
/// done (or failed). Which requests are kept follows the request-log settings. Never slows or fails a request: the
/// queue drops entries when the database falls behind.
/// </summary>
public sealed partial class RequestLogMiddleware(
    RequestDelegate next,
    RequestLogWriter writer,
    ISiteSettingsService settings,
    TimeProvider time
)
{
    /// <summary>Set by the forwarded-headers middleware when it took the client address from a trusted proxy.</summary>
    private const string TrustedProxyMarker = "X-Original-For";

    private static readonly HashSet<string> StaticRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "lib",
        "css",
        "js",
        "fonts",
        "img",
        "images",
        "assets",
    };

    [GeneratedRegex("(?i)code|state|token|pass|secret|key|signature|sig$|^edit$|^returnurl$")]
    private static partial Regex SecretParam();

    public async Task InvokeAsync(HttpContext context)
    {
        var started = Stopwatch.GetTimestamp();
        var utc = time.GetUtcNow().UtcDateTime;
        var failed = false;
        try
        {
            await next(context);
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            try
            {
                var s = await settings.GetAsync(CancellationToken.None);
                if (s.RequestLogEnabled && Build(context, s, utc, Stopwatch.GetElapsedTime(started), failed) is { } entry)
                {
                    writer.TryWrite(entry);
                }
            }
            catch
            {
                // The log is a by-product; it never changes what the visitor gets.
            }
        }
    }

    internal static RequestLogEntry? Build(HttpContext context, SiteSettings s, DateTime utc, TimeSpan elapsed, bool failed)
    {
        var request = context.Request;
        var path = Diagnostics.SensitivePaths.Redact(request.PathBase.Add(request.Path).Value) ?? "/";
        if (Diagnostics.HealthEndpoint.IsHealthPath(request.Path.Value))
            return null; // the deploy check and uptime pings stay out of the traffic log
        var isStatic = IsStatic(path);
        if (isStatic && !s.RequestLogStaticFiles)
            return null;

        var ua = request.Headers.UserAgent.ToString();
        var info = UserAgentInfo.Parse(ua);
        if (info.IsBot && !s.RequestLogBots)
            return null;

        // Pages the owner opens while viewing as a user are the owner's traffic, not the user's.
        var (userId, isOwner) = Features.ViewAs.ViewAsState.Of(context) is { } viewing ? (viewing.Session.OwnerUserId, true) : Who(context.User);
        if (isOwner && !s.RequestLogOwner)
            return null;

        var trusted = request.Headers.ContainsKey(TrustedProxyMarker);
        return new RequestLogEntry(
            utc,
            request.Method,
            Cap(path, 500)!,
            s.RequestLogQueryStrings ? Cap(RedactQuery(request.QueryString.Value), 1000) : null,
            failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode,
            (int)Math.Min(int.MaxValue, Math.Max(0, elapsed.TotalMilliseconds)),
            ClientIp.Of(context),
            trusted ? Country(request.Headers["CF-IPCountry"].ToString()) : null,
            trusted ? Cap(Header(request, "cf-region"), 100) : null,
            trusted ? Cap(Header(request, "cf-ipcity"), 100) : null,
            Cap(ua.Length == 0 ? null : ua, 500),
            info.Device,
            info.Os,
            info.Browser,
            info.IsBot,
            isStatic,
            userId,
            isOwner,
            Cap(RefererWithoutQuery(request.Headers.Referer.ToString()), 500),
            Diagnostics.TraceRef.Current(context),
            isStatic ? null : RouteOf(context) // static files are endpoints of their own; they are not routes to report
        );
    }

    private const string OriginalEndpointKey = "RequestLog.OriginalEndpoint";

    /// <summary>
    /// <c>HttpContext.Items</c> key a middleware that answers before routing sets to name the route it stands for (the legacy redirects set
    /// <c>legacy:&lt;old pattern&gt;</c>), because such a request has no matched endpoint. <see cref="RouteOf"/> reads it first.
    /// </summary>
    public const string RouteOverrideKey = "RequestLog.RouteOverride";

    /// <summary>
    /// Called in a re-run of the request: a bodiless error re-run as the status page, or an exception re-run as the error
    /// page. The re-run replaces the endpoint, and the feature that names the original endpoint is no longer on the context
    /// when the request is logged, so the original one (null when none matched) is kept in <c>Items</c> here.
    /// </summary>
    internal static void KeepOriginalEndpoint(HttpContext context)
    {
        if (context.Features.Get<IStatusCodeReExecuteFeature>() is { } reExecuted)
            context.Items[OriginalEndpointKey] = reExecuted.Endpoint;
        else if (context.Features.Get<IExceptionHandlerFeature>() is { } handled)
            context.Items[OriginalEndpointKey] = handled.Endpoint;
    }

    /// <summary>
    /// The route template the request matched, read after the request ran. A request that was re-run (see
    /// <see cref="KeepOriginalEndpoint"/>) has the endpoint the original request matched, not the page that answered it.
    /// </summary>
    internal static string? RouteOf(HttpContext context)
    {
        if (context.Items.TryGetValue(RouteOverrideKey, out var overridden) && overridden is string named && named.Length > 0)
            return Cap(named, 200);
        var endpoint = context.Items.TryGetValue(OriginalEndpointKey, out var original) ? original as Endpoint : context.GetEndpoint();
        if (endpoint is not RouteEndpoint route)
            return null;
        var template = route.RoutePattern.RawText;
        // A conventional route ({controller}/{action}) has one template for every page it serves, so the names say which page.
        if (
            template is not null
            && (template.Contains("{controller", StringComparison.Ordinal) || template.Contains("{action", StringComparison.Ordinal))
            && endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
        )
            return Cap($"{action.ControllerName}/{action.ActionName}", 200);
        return Cap(template, 200);
    }

    internal static string? RefererWithoutQuery(string referer)
    {
        referer = Diagnostics.SensitivePaths.Redact(referer) ?? "";
        var boundary = referer.AsSpan().IndexOfAny('?', '#');
        var path = boundary < 0 ? referer : referer[..boundary];
        return path.Length == 0 ? null : path;
    }

    internal static bool IsStatic(string path)
    {
        var trimmed = path.TrimStart('/');
        var slash = trimmed.IndexOf('/');
        if (slash > 0 && StaticRoots.Contains(trimmed[..slash]))
            return true;
        return Path.HasExtension(path);
    }

    internal static (long? UserId, bool IsOwner) Who(ClaimsPrincipal user)
    {
        long? id = null;
        var site = user.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType != AdminAuth.Scheme);
        if (
            site is not null
            && long.TryParse(site.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var uid)
        )
            id = uid;
        return (id, user.IsInRole(Roles.Owner));
    }

    /// <summary>The query string with secret-looking values (OAuth code/state, tokens, keys) replaced by ***.</summary>
    internal static string? RedactQuery(string? query)
    {
        if (string.IsNullOrEmpty(query) || query == "?")
            return null;
        var parsed = QueryHelpers.ParseQuery(query);
        var sb = new StringBuilder();
        foreach (var (key, values) in parsed)
        {
            foreach (var v in values.Count == 0 ? new string?[] { "" } : values.ToArray())
            {
                sb.Append(sb.Length == 0 ? '?' : '&').Append(key).Append('=').Append(SecretParam().IsMatch(key) ? "***" : v);
            }
        }

        return sb.ToString();
    }

    private static string? Country(string? code) =>
        code is { Length: 2 } && char.IsAsciiLetter(code[0]) && char.IsAsciiLetter(code[1]) && code != "XX"
            ? code.ToUpperInvariant()
            : null;

    /// <summary>
    /// A Cloudflare location header. Kestrel reads header bytes as Latin-1, so a UTF-8 city name ("São Paulo", "القاهرة")
    /// arrives garbled; turn it back into the text Cloudflare sent.
    /// </summary>
    private static string? Header(HttpRequest request, string name)
    {
        var raw = request.Headers[name].ToString();
        if (raw.Length == 0)
            return null;
        if (raw.All(c => c < 0x80))
            return raw;
        if (raw.Any(c => c > 0xFF))
            return raw; // already decoded
        try
        {
            var bytes = raw.Select(c => (byte)c).ToArray();
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return raw;
        }
    }

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];
}

/// <summary>
/// Saves request-log entries in batches from a bounded queue, and deletes rows past
/// <see cref="SiteSettings.RequestLogRetentionDays"/> (0 keeps them forever) about once an hour.
/// </summary>
public sealed class RequestLogWriter(
    IMySqlDb db,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<RequestLogWriter>? logger = null
) : BackgroundService
{
    public const int Capacity = 20_000;
    public const int BatchSize = 500;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private readonly Channel<RequestLogEntry> _queue = Channel.CreateBounded<RequestLogEntry>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true }
    );

    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    public bool TryWrite(RequestLogEntry entry) => _queue.Writer.TryWrite(entry);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => WriteLoopAsync(stoppingToken));

    private async Task WriteLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                    await PruneIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "The request-log write failed; it will run again at the next tick");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await FlushAsync(CancellationToken.None).ConfigureAwait(false); // whatever arrived before shutdown
    }

    /// <summary>Saves everything queued so far. Safe to call from anywhere (tests, the traffic page before it reads).</summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var batch = new List<RequestLogEntry>(BatchSize);
            while (_queue.Reader.TryRead(out var entry))
            {
                batch.Add(entry);
                if (batch.Count == BatchSize)
                {
                    await InsertAsync(batch).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                await InsertAsync(batch).ConfigureAwait(false);
        }
        finally
        {
            _flushGate.Release();
        }
    }

    private async Task InsertAsync(List<RequestLogEntry> batch)
    {
        try
        {
            // One multi-row INSERT per batch.
            var sql = new StringBuilder(
                "INSERT INTO request_log (utc, method, path, query, status, duration_ms, ip, country, region, city, user_agent, device, os, browser, "
                    + "is_bot, is_static, user_id, is_owner, referer, trace_id, route) VALUES "
            );
            var args = new Dapper.DynamicParameters();
            for (var i = 0; i < batch.Count; i++)
            {
                var e = batch[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(
                    $"(@u{i},@m{i},@p{i},@q{i},@s{i},@d{i},@ip{i},@c{i},@r{i},@ci{i},@ua{i},@dv{i},@o{i},@b{i},@bt{i},@st{i},@us{i},@ow{i},@rf{i},@tr{i},@rt{i})"
                );
                args.Add($"u{i}", e.Utc);
                args.Add($"m{i}", e.Method);
                args.Add($"p{i}", e.Path);
                args.Add($"q{i}", e.Query);
                args.Add($"s{i}", e.Status);
                args.Add($"d{i}", e.DurationMs);
                args.Add($"ip{i}", e.Ip);
                args.Add($"c{i}", e.Country);
                args.Add($"r{i}", e.Region);
                args.Add($"ci{i}", e.City);
                args.Add($"ua{i}", e.UserAgent);
                args.Add($"dv{i}", e.Device);
                args.Add($"o{i}", e.Os);
                args.Add($"b{i}", e.Browser);
                args.Add($"bt{i}", e.IsBot);
                args.Add($"st{i}", e.IsStatic);
                args.Add($"us{i}", e.UserId);
                args.Add($"ow{i}", e.IsOwner);
                args.Add($"rf{i}", e.Referer);
                args.Add($"tr{i}", e.TraceId);
                args.Add($"rt{i}", e.Route);
            }

            await db.ExecuteAsync(sql.ToString(), args, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving {Count} request-log entries failed; they are dropped", batch.Count);
        }
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        try
        {
            var days = (await settings.GetAsync(ct).ConfigureAwait(false)).RequestLogRetentionDays;
            if (days > 0)
                await PruneAsync(now - TimeSpan.FromDays(days), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning the request log failed");
        }
    }

    /// <summary>Deletes rows older than <paramref name="cutoff"/> in chunks, so a long backlog never locks the table for long.</summary>
    public async Task PruneAsync(DateTime cutoff, CancellationToken ct = default)
    {
        while (
            await db.ExecuteAsync("DELETE FROM request_log WHERE utc < @cutoff LIMIT 5000", new { cutoff }, ct).ConfigureAwait(false)
            == 5000
        ) { }
    }
}
