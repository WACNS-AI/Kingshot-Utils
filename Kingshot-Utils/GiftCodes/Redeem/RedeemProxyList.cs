using System.Diagnostics;
using System.Net;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GiftCodes.Redeem;

/// <summary>The last check of one stored proxy (by <see cref="RedeemProxy.Id"/>). Kept in the site settings.</summary>
public sealed record GiftProxyCheck(string Id, bool Ok, string Message, int? LatencyMs, DateTime CheckedUtc);

/// <summary>One stored proxy and its last check, as the admin page lists them.</summary>
public sealed record GiftProxyEntry(RedeemProxy Proxy, GiftProxyCheck? Check);

/// <summary>What one proxy's check said, for the import report.</summary>
public sealed record GiftProxyReportLine(string Label, string Outcome, string? Message);

public sealed record GiftProxyImport(
    int Added,
    int Known,
    int NotWorking,
    int Unreadable,
    int TooMany,
    IReadOnlyList<GiftProxyReportLine> Lines
);

public interface IRedeemProxyChecker
{
    /// <summary>Asks the owner's check address through the proxy. Any HTTP answer means the proxy works (407 aside).</summary>
    Task<GiftProxyCheck> CheckAsync(RedeemProxy proxy, string url, TimeSpan timeout, CancellationToken ct);
}

public sealed class RedeemProxyChecker(TimeProvider time) : IRedeemProxyChecker
{
    public async Task<GiftProxyCheck> CheckAsync(RedeemProxy proxy, string url, TimeSpan timeout, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler
        {
            Proxy = proxy.ToWebProxy(),
            UseProxy = true,
            ConnectTimeout = timeout,
            AllowAutoRedirect = false,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var watch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "KingshotUtils/1.0 (alliance gift-code helper; proxy check)");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var ms = (int)watch.ElapsedMilliseconds;
            return response.StatusCode == HttpStatusCode.ProxyAuthenticationRequired
                ? Done(false, "The proxy refused the credentials (HTTP 407)", null)
                : Done(true, "HTTP " + (int)response.StatusCode, ms);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Done(false, $"No answer within {timeout.TotalSeconds:0} s", null);
        }
        catch (HttpRequestException ex)
        {
            var message = ex.InnerException is { } inner && inner.Message != ex.Message ? ex.Message + " " + inner.Message : ex.Message;
            return Done(false, message.Length > 200 ? message[..200] : message, null);
        }

        GiftProxyCheck Done(bool ok, string message, int? ms) => new(proxy.Id, ok, message, ms, time.GetUtcNow().UtcDateTime);
    }
}

/// <summary>
/// The owner's proxy list: stored encrypted (<see cref="SiteSettings.GiftRedeemProxiesProtected"/>, one canonical
/// proxy per line) with the last check of each (<see cref="SiteSettings.GiftRedeemProxyChecks"/>). A proxy is added
/// only after a check through it reaches the owner's check address.
/// </summary>
public sealed class RedeemProxyList(ISiteSettingsService settings, ISecretProtector protector, IRedeemProxyChecker checker)
{
    public const int MaxProxies = 50;

    /// <summary>Proxies checked at the same time.</summary>
    public const int Parallel = 10;

    public IReadOnlyList<GiftProxyEntry> Entries(SiteSettings s)
    {
        var checks = s.GiftRedeemProxyChecks.ToDictionary(c => c.Id, StringComparer.Ordinal);
        return RedeemExits.StoredProxies(protector, s).Select(p => new GiftProxyEntry(p, checks.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>Checks every new proxy in <paramref name="text"/> and adds the ones that work.</summary>
    public async Task<GiftProxyImport> ImportAsync(string? text, string defaultScheme, CancellationToken ct)
    {
        var (parsed, unreadable) = RedeemProxy.ParseList(text, defaultScheme);
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var stored = RedeemExits.StoredProxies(protector, s);
        var lines = new List<GiftProxyReportLine>(unreadable.Select(u => new GiftProxyReportLine(u, "unreadable", null)));
        var known = parsed.Where(p => stored.Any(x => x.Canonical == p.Canonical)).ToList();
        lines.AddRange(known.Select(p => new GiftProxyReportLine(p.Label, "known", null)));
        var fresh = parsed.Except(known).ToList();

        var checks = await CheckManyAsync(fresh, s, ct).ConfigureAwait(false);
        var working = fresh.Where(p => checks[p.Id].Ok).ToList();
        foreach (var p in fresh.Where(p => !checks[p.Id].Ok))
            lines.Add(new GiftProxyReportLine(p.Label, "failed", checks[p.Id].Message));

        // The checks took a while: build on the settings as they are now.
        s = await settings.GetAsync(ct).ConfigureAwait(false);
        stored = RedeemExits.StoredProxies(protector, s);
        var room = Math.Max(0, MaxProxies - stored.Count);
        var added = working.Where(p => stored.All(x => x.Canonical != p.Canonical)).Take(room).ToList();
        foreach (var p in working)
            lines.Add(
                added.Contains(p)
                    ? new GiftProxyReportLine(p.Label, "added", checks[p.Id].Message + Ms(checks[p.Id]))
                    : new GiftProxyReportLine(p.Label, "too-many", null)
            );
        if (added.Count > 0)
            await SaveAsync(s, [.. stored, .. added], Merge(s.GiftRedeemProxyChecks, added.Select(p => checks[p.Id])), ct)
                .ConfigureAwait(false);

        return new GiftProxyImport(
            added.Count,
            known.Count,
            fresh.Count - working.Count,
            unreadable.Count,
            working.Count - added.Count,
            lines
        );
    }

    /// <summary>Checks every stored proxy and keeps the results. Returns (working, not working).</summary>
    public async Task<(int Working, int NotWorking)> CheckAllAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var checks = await CheckManyAsync(RedeemExits.StoredProxies(protector, s), s, ct).ConfigureAwait(false);
        s = await settings.GetAsync(ct).ConfigureAwait(false);
        await SaveAsync(s, RedeemExits.StoredProxies(protector, s), Merge(s.GiftRedeemProxyChecks, checks.Values), ct)
            .ConfigureAwait(false);
        return (checks.Values.Count(c => c.Ok), checks.Values.Count(c => !c.Ok));
    }

    /// <summary>Checks every stored proxy again, then removes the ones that do not work. Returns (removed, kept).</summary>
    public async Task<(int Removed, int Kept)> RemoveNotWorkingAsync(CancellationToken ct)
    {
        await CheckAllAsync(ct).ConfigureAwait(false);
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var entries = Entries(s);
        var keep = entries.Where(e => e.Check is not { Ok: false }).Select(e => e.Proxy).ToList();
        if (keep.Count < entries.Count)
            await SaveAsync(s, keep, s.GiftRedeemProxyChecks, ct).ConfigureAwait(false);
        return (entries.Count - keep.Count, keep.Count);
    }

    public async Task<bool> RemoveAsync(string id, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var stored = RedeemExits.StoredProxies(protector, s);
        var left = stored.Where(p => p.Id != id).ToList();
        if (left.Count == stored.Count)
            return false;
        await SaveAsync(s, left, s.GiftRedeemProxyChecks, ct).ConfigureAwait(false);
        return true;
    }

    public async Task<int> RemoveAllAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var count = RedeemExits.StoredProxies(protector, s).Count;
        await SaveAsync(s, [], [], ct).ConfigureAwait(false);
        return count;
    }

    private async Task<Dictionary<string, GiftProxyCheck>> CheckManyAsync(
        IReadOnlyList<RedeemProxy> proxies,
        SiteSettings s,
        CancellationToken ct
    )
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(s.GiftRedeemProxyCheckSeconds, 3, 60));
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, GiftProxyCheck>(StringComparer.Ordinal);
        await System
            .Threading.Tasks.Parallel.ForEachAsync(
                proxies,
                new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct },
                async (p, token) =>
                    results[p.Id] = await checker.CheckAsync(p, s.GiftRedeemProxyCheckUrl, timeout, token).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        return new Dictionary<string, GiftProxyCheck>(results, StringComparer.Ordinal);
    }

    private static List<GiftProxyCheck> Merge(IEnumerable<GiftProxyCheck> old, IEnumerable<GiftProxyCheck> fresh)
    {
        var map = old.ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var c in fresh)
            map[c.Id] = c;
        return [.. map.Values];
    }

    private Task SaveAsync(SiteSettings s, List<RedeemProxy> proxies, IEnumerable<GiftProxyCheck> checks, CancellationToken ct)
    {
        var ids = proxies.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return settings.SaveAsync(
            s with
            {
                GiftRedeemProxiesProtected =
                    proxies.Count == 0
                        ? null
                        : protector.Protect(SecretPurposes.GiftRedeemProxies, string.Join("\n", proxies.Select(p => p.Canonical))),
                GiftRedeemProxyChecks = checks.Where(c => ids.Contains(c.Id)).ToList(),
            },
            ct
        );
    }

    private static string Ms(GiftProxyCheck c) => c.LatencyMs is { } ms ? $" · {ms} ms" : "";
}
