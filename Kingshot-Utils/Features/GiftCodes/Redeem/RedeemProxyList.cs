using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The last check of one stored proxy (by <see cref="RedeemProxy.Id"/>). Kept in the site settings.</summary>
public sealed record GiftProxyCheck(string Id, bool Ok, string Message, int? LatencyMs, DateTime CheckedUtc);

/// <summary>One stored proxy and its last check, as the admin page lists them.</summary>
public sealed record GiftProxyEntry(RedeemProxy Proxy, GiftProxyCheck? Check);

/// <summary>What one proxy's check said, for the import report.</summary>
public sealed record GiftProxyReportLine(string Label, string Outcome, string? Message);

/// <param name="Skipped">Read but not checked: the list filled up first, or the owner stopped the import.</param>
/// <param name="Lines">The report, at most <see cref="RedeemProxyList.ReportLines"/> lines; the counts cover everything.</param>
public sealed record GiftProxyImport(
    int Added,
    int Known,
    int NotWorking,
    int Unreadable,
    int TooMany,
    IReadOnlyList<GiftProxyReportLine> Lines,
    int Skipped = 0,
    bool Stopped = false
);

/// <summary>How far a run of proxy checks has got. Read from the admin page while the checks run.</summary>
public sealed class ProxyProgress
{
    private int _total;
    private int _done;

    public int Total
    {
        get => Volatile.Read(ref _total);
        set => Volatile.Write(ref _total, value);
    }

    public int Done => Volatile.Read(ref _done);

    public void Step() => Interlocked.Increment(ref _done);
}

public interface IRedeemProxyChecker
{
    /// <summary>Asks the owner's check address through the proxy. Any HTTP answer means the proxy works (407 aside).</summary>
    Task<GiftProxyCheck> CheckAsync(RedeemProxy proxy, string url, TimeSpan timeout, CancellationToken ct);
}

public sealed class RedeemProxyChecker(TimeProvider time, Kingshot_Utils.Staging.StagingMode? staging = null) : IRedeemProxyChecker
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
        using var client = new HttpClient(Kingshot_Utils.Staging.StagingOutboundGuard.Wrap(handler, staging)) { Timeout = Timeout.InfiniteTimeSpan };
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
/// only after a check through it reaches the owner's check address. The long runs (import, check all, remove not
/// working) take a <paramref name="stop"/> token: stopping keeps what was found so far.
/// </summary>
public sealed class RedeemProxyList(ISiteSettingsService settings, ISecretProtector protector, IRedeemProxyChecker checker)
{
    /// <summary>The highest list size and check concurrency the owner may set.</summary>
    public const int MaxProxiesLimit = 3000;

    public const int MaxParallelLimit = 100;

    /// <summary>Report lines kept for the page; a big import's report would otherwise be thousands of lines.</summary>
    public const int ReportLines = 300;

    public static int MaxProxies(SiteSettings s) => Math.Clamp(s.GiftRedeemProxyMax, 1, MaxProxiesLimit);

    public IReadOnlyList<GiftProxyEntry> Entries(SiteSettings s)
    {
        var checks = s.GiftRedeemProxyChecks.ToDictionary(c => c.Id, StringComparer.Ordinal);
        return RedeemExits.StoredProxies(protector, s).Select(p => new GiftProxyEntry(p, checks.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>
    /// Checks the new proxies in <paramref name="texts"/> (each source read on its own) in order and adds the ones that
    /// work, until the list is full.
    /// </summary>
    public async Task<GiftProxyImport> ImportAsync(
        IReadOnlyList<string> texts,
        string defaultScheme,
        CancellationToken stop,
        ProxyProgress? progress = null
    )
    {
        var (parsed, unreadable) = RedeemProxy.ParseLists(texts, defaultScheme);
        var s = await settings.GetAsync(CancellationToken.None).ConfigureAwait(false);
        var storedKeys = RedeemExits.StoredProxies(protector, s).Select(p => p.Canonical).ToHashSet(StringComparer.Ordinal);
        var known = parsed.Where(p => storedKeys.Contains(p.Canonical)).ToList();
        var fresh = parsed.Where(p => !storedKeys.Contains(p.Canonical)).ToList();
        var room = Math.Max(0, MaxProxies(s) - storedKeys.Count);

        progress?.Total = room == 0 ? 0 : fresh.Count;
        var (checks, stopped) =
            room == 0
                ? (new Dictionary<string, GiftProxyCheck>(StringComparer.Ordinal), false)
                : await CheckManyAsync(fresh, s, progress, room, stop).ConfigureAwait(false);
        var working = fresh.Where(p => checks.GetValueOrDefault(p.Id) is { Ok: true }).ToList();
        var failed = fresh.Where(p => checks.GetValueOrDefault(p.Id) is { Ok: false }).ToList();
        var skipped = fresh.Where(p => !checks.ContainsKey(p.Id)).ToList();

        // The checks took a while: build on the settings as they are now.
        s = await settings.GetAsync(CancellationToken.None).ConfigureAwait(false);
        var stored = RedeemExits.StoredProxies(protector, s);
        storedKeys = stored.Select(p => p.Canonical).ToHashSet(StringComparer.Ordinal);
        room = Math.Max(0, MaxProxies(s) - stored.Count);
        var added = working.Where(p => !storedKeys.Contains(p.Canonical)).Take(room).ToList();
        var addedIds = added.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        if (added.Count > 0)
        {
            await SaveAsync(s, [.. stored, .. added], Merge(s.GiftRedeemProxyChecks, added.Select(p => checks[p.Id])))
                .ConfigureAwait(false);
        }

        // Added first, then what did not work, then the rest: the lines the owner most wants to see.
        var lines = new List<GiftProxyReportLine>();
        lines.AddRange(added.Select(p => new GiftProxyReportLine(p.Label, "added", checks[p.Id].Message + Ms(checks[p.Id]))));
        lines.AddRange(failed.Select(p => new GiftProxyReportLine(p.Label, "failed", checks[p.Id].Message)));
        lines.AddRange(working.Where(p => !addedIds.Contains(p.Id)).Select(p => new GiftProxyReportLine(p.Label, "too-many", null)));
        lines.AddRange(known.Select(p => new GiftProxyReportLine(p.Label, "known", null)));
        lines.AddRange(unreadable.Select(u => new GiftProxyReportLine(u, "unreadable", null)));
        lines.AddRange(skipped.Select(p => new GiftProxyReportLine(p.Label, "skipped", null)));

        return new GiftProxyImport(
            added.Count,
            known.Count,
            failed.Count,
            unreadable.Count,
            working.Count - added.Count,
            lines.Take(ReportLines).ToList(),
            skipped.Count,
            stopped
        );
    }

    /// <summary>Checks every stored proxy and keeps the results. Returns (working, not working, stopped).</summary>
    public async Task<(int Working, int NotWorking, bool Stopped)> CheckAllAsync(CancellationToken stop, ProxyProgress? progress = null)
    {
        var s = await settings.GetAsync(CancellationToken.None).ConfigureAwait(false);
        var proxies = RedeemExits.StoredProxies(protector, s);
        progress?.Total = proxies.Count;
        var (checks, stopped) = await CheckManyAsync(proxies, s, progress, null, stop).ConfigureAwait(false);
        s = await settings.GetAsync(CancellationToken.None).ConfigureAwait(false);
        await SaveAsync(s, RedeemExits.StoredProxies(protector, s), Merge(s.GiftRedeemProxyChecks, checks.Values)).ConfigureAwait(false);
        return (checks.Values.Count(c => c.Ok), checks.Values.Count(c => !c.Ok), stopped);
    }

    /// <summary>
    /// Checks every stored proxy again, then removes the ones that do not work. Stopped part way, it removes nothing.
    /// Returns (removed, kept, stopped).
    /// </summary>
    public async Task<(int Removed, int Kept, bool Stopped)> RemoveNotWorkingAsync(CancellationToken stop, ProxyProgress? progress = null)
    {
        var (_, _, stopped) = await CheckAllAsync(stop, progress).ConfigureAwait(false);
        var s = await settings.GetAsync(CancellationToken.None).ConfigureAwait(false);
        var entries = Entries(s);
        if (stopped)
            return (0, entries.Count, true);
        var keep = entries.Where(e => e.Check is not { Ok: false }).Select(e => e.Proxy).ToList();
        if (keep.Count < entries.Count)
            await SaveAsync(s, keep, s.GiftRedeemProxyChecks).ConfigureAwait(false);
        return (entries.Count - keep.Count, keep.Count, false);
    }

    public async Task<bool> RemoveAsync(string id, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var stored = RedeemExits.StoredProxies(protector, s);
        var left = stored.Where(p => p.Id != id).ToList();
        if (left.Count == stored.Count)
            return false;
        await SaveAsync(s, left, s.GiftRedeemProxyChecks).ConfigureAwait(false);
        return true;
    }

    public async Task<int> RemoveAllAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var count = RedeemExits.StoredProxies(protector, s).Count;
        await SaveAsync(s, [], []).ConfigureAwait(false);
        return count;
    }

    /// <summary>
    /// Checks the proxies, <see cref="SiteSettings.GiftRedeemProxyCheckParallel"/> at a time, in order. Ends early once
    /// <paramref name="enough"/> work or <paramref name="stop"/> fires; a proxy whose check did not finish is left out.
    /// </summary>
    private async Task<(Dictionary<string, GiftProxyCheck> Checks, bool Stopped)> CheckManyAsync(
        IReadOnlyList<RedeemProxy> proxies,
        SiteSettings s,
        ProxyProgress? progress,
        int? enough,
        CancellationToken stop
    )
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(s.GiftRedeemProxyCheckSeconds, 3, 60));
        var parallel = Math.Clamp(s.GiftRedeemProxyCheckParallel, 1, MaxParallelLimit);
        var results = new ConcurrentDictionary<string, GiftProxyCheck>(StringComparer.Ordinal);
        using var done = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var working = 0;
        try
        {
            await System
                .Threading.Tasks.Parallel.ForEachAsync(
                    proxies,
                    new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = done.Token },
                    async (p, token) =>
                    {
                        // Cancelling the loop is not instant: workers already running keep taking items until they
                        // notice. The working count is the earliest signal, so a full list stops new checks at once.
                        if (token.IsCancellationRequested || (enough is { } full && Volatile.Read(ref working) >= full))
                            return;
                        var check = await checker.CheckAsync(p, s.GiftRedeemProxyCheckUrl, timeout, token).ConfigureAwait(false);
                        results[p.Id] = check;
                        progress?.Step();
                        if (check.Ok && enough is { } n && Interlocked.Increment(ref working) >= n)
                            await done.CancelAsync().ConfigureAwait(false);
                    }
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (done.IsCancellationRequested) { }

        return (new Dictionary<string, GiftProxyCheck>(results, StringComparer.Ordinal), stop.IsCancellationRequested);
    }

    private static List<GiftProxyCheck> Merge(IEnumerable<GiftProxyCheck> old, IEnumerable<GiftProxyCheck> fresh)
    {
        var map = old.ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var c in fresh)
            map[c.Id] = c;
        return [.. map.Values];
    }

    private Task SaveAsync(SiteSettings s, List<RedeemProxy> proxies, IEnumerable<GiftProxyCheck> checks)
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
            CancellationToken.None
        );
    }

    private static string Ms(GiftProxyCheck c) => c.LatencyMs is { } ms ? $" · {ms} ms" : "";
}
