using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// Loads <see cref="QuotaFacts"/>: counts of what is tracked, what <c>api_calls</c> shows over the last days (cost factors, website hit ratios,
/// averages) and the key limits. The counts and observations are cached for <c>quota.facts_cache_minutes</c>; the limits are read from the last
/// finished usage check every time (memory only), so a fresh check shows at once. A failed read keeps the last good facts.
/// </summary>
public sealed class QuotaFactsService(
    ApiCallLog calls,
    WatchlistStore watchlist,
    StoredResourceStore store,
    ApiKeyUsageService keyUsage,
    ISiteSettingsService site,
    ISettings settings,
    TimeProvider time,
    GovernorLinkStore? links = null,
    ILogger<QuotaFactsService>? logger = null,
    Intel.Targets.ITargetStats? targetStats = null,
    Intel.Targets.TargetStore? targetStore = null,
    Transfers.TransferStore? transfers = null
)
{
    public const int ObservedDays = 7;

    private sealed record Cached(QuotaFacts Facts, DateTimeOffset At);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Cached? _cache;

    public async Task<QuotaFacts> GetAsync(CancellationToken ct = default)
    {
        var minutes = await settings.GetAsync(QuotaSettings.FactsCacheMinutes, ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var cached = _cache;
        if (cached is null || now - cached.At >= TimeSpan.FromMinutes(minutes))
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                cached = _cache;
                if (cached is null || now - cached.At >= TimeSpan.FromMinutes(minutes))
                {
                    try
                    {
                        cached = new Cached(await LoadAsync(ct).ConfigureAwait(false), now);
                        _cache = cached;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger?.LogWarning(ex, "Reading the quota planner's inputs failed; the last ones are used");
                        cached ??= new Cached(QuotaFacts.Empty, now);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        return WithCapacity(cached.Facts, await site.GetAsync(ct).ConfigureAwait(false));
    }

    /// <summary>The key limits from the last usage check (never a MightPulse call: <c>/usage</c> is free and the check ran already).</summary>
    private QuotaFacts WithCapacity(QuotaFacts facts, SiteSettings s)
    {
        var status = keyUsage.Status();
        var rows = status.Last?.Summary.Keys.Where(k => k.Usage is { Daily.Limit: not null, Minute.Limit: not null }).ToList() ?? [];
        var reserve = Math.Max(0, s.InteractiveDailyReserve);

        // One allowance per account group (keys in a group share it); the reserve is kept per key by QuotaGovernor, so per group here too.
        var groups = rows.GroupBy(r => r.AccountGroup, StringComparer.OrdinalIgnoreCase).ToList();
        long daily = 0,
            background = 0,
            mightyBackground = 0;
        var perMinute = 0;
        var mighty = 0;
        foreach (var g in groups)
        {
            var limit = g.Min(r => r.Usage!.Daily!.Limit!.Value);
            daily += limit;
            perMinute += g.Min(r => r.Usage!.Minute!.Limit!.Value);
            background += Math.Max(0, limit - reserve);
            if (g.Any(r => r.Usage!.Mighty == true))
            {
                mighty++;
                mightyBackground += Math.Max(0, limit - reserve);
            }
        }

        return facts with
        {
            ActiveKeys = rows.Count,
            MightyKeys = mighty,
            PerMinuteCapacity = perMinute,
            DailyCapacity = (int)Math.Min(int.MaxValue, daily),
            BackgroundDailyCapacity = (int)Math.Min(int.MaxValue, background),
            MightyBackgroundDailyCapacity = (int)Math.Min(int.MaxValue, mightyBackground),
            CapacityCheckedUtc = status.Last?.CheckedUtc,
            CapacityCheckFailed = status.FailedUtc is not null,
            CapacityChecking = status.Checking,
        };
    }

    private async Task<QuotaFacts> LoadAsync(CancellationToken ct)
    {
        var s = await site.GetAsync(ct).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var from = today.AddDays(-ObservedDays);

        // The last full days: today is partial and would drag the average down.
        var observed = await calls.ObservedAsync(from, today, ct).ConfigureAwait(false);
        var sites = await calls.SiteKindsAsync(from, today, ct).ConfigureAwait(false);

        var byKind = new Dictionary<string, ObservedCost>(StringComparer.Ordinal);
        foreach (var g in observed.GroupBy(r => r.Kind, StringComparer.Ordinal))
        {
            var total = g.Sum(r => r.Calls);
            var spent = g.Sum(r => r.Spent);
            var perDay = g.GroupBy(r => r.Day).Select(d => d.Sum(r => r.Calls)).ToList();
            var site1 = sites.FirstOrDefault(x => x.Kind == g.Key);
            var sample = site1 is null ? 0 : site1.Answered + site1.NotUsed;
            byKind[g.Key] = new ObservedCost(
                total,
                total > 0 ? (double)spent / total : 0,
                sample > 0 ? (double)site1!.Answered / sample : null,
                sample,
                total / (double)ObservedDays,
                perDay.Count == 0 ? 0 : perDay.Max()
            );
        }

        // A kind the website answered but no API call used: still worth its hit ratio.
        foreach (var x in sites.Where(x => !byKind.ContainsKey(x.Kind)))
        {
            var sample = x.Answered + x.NotUsed;
            byKind[x.Kind] = new ObservedCost(0, 0, sample > 0 ? (double)x.Answered / sample : null, sample, 0, 0);
        }

        var bySourceKind = observed
            .GroupBy(r => (r.Source, r.Kind))
            .Select(g => new ObservedSourceKind(g.Key.Source, g.Key.Kind, g.Sum(r => r.Calls) / (double)ObservedDays, g.Sum(r => r.Calls)))
            .ToList();
        // The visitors lane is added to quota units, so convert each kind's requests with its observed cost (a batch for many ids
        // costs more than one unit); a kind with no observed cost counts one unit a request.
        var visitors = bySourceKind
            .Where(r => r.Source is ApiCallSource.Visitor or ApiCallSource.RefreshButton)
            .Sum(r => r.AvgPerDay * (byKind.TryGetValue(r.Kind, out var cost) && cost.CostFactor > 0 ? cost.CostFactor : 1));

        var entries = await watchlist.ListAsync(ct).ConfigureAwait(false);
        var alliances = entries.Where(e => e.Kind == WatchKind.Alliance).Select(e => (e.Kid, e.Tag)).ToHashSet();
        if (s.HomeKingdomId is { } homeKid && !string.IsNullOrWhiteSpace(s.HomeAllianceTag))
            alliances.Add((homeKid, s.HomeAllianceTag));
        var linked = s.SnapshotLinkedPlayers && links is not null ? (await links.AllGovernorIdsAsync(ct).ConfigureAwait(false)).Count : 0;

        var tracked = targetStats is null ? null : await targetStats.DistinctTrackedAsync(ct).ConfigureAwait(false);
        var members = targetStore is null ? null : await targetStore.UserDistinctCountsAsync(ct).ConfigureAwait(false);
        var windows = transfers is null ? [] : await transfers.WindowsAsync(ct).ConfigureAwait(false);
        return QuotaFacts.Empty with
        {
            TargetsTotal = tracked?.Total ?? 0,
            TargetPlayers = members?.Players ?? 0,
            TargetAlliances = members?.Alliances ?? 0,
            TargetKingdoms = members?.Kingdoms ?? 0,
            TransferGroups = windows.FirstOrDefault(w => w.Groups.Count > 0)?.Groups.Count ?? 0,
            WatchedAlliances = alliances.Count,
            WatchedPlayers = entries.Count(e => e.Kind == WatchKind.Player),
            LinkedPlayers = linked,
            CrawlerKingdoms = s.CrawlerKingdoms.Count,
            KvkPrepDayMinutes = await PrepDayMinutesAsync(s, ct).ConfigureAwait(false),
            Observed = byKind,
            VisitorCallsPerDay = visitors,
            BySourceKind = bySourceKind,
            ObservedDays = ObservedDays,
        };
    }

    /// <summary>The average length of the home kingdom's stored battle days in minutes; a full day (1440) when there is no stored copy.</summary>
    private async Task<double> PrepDayMinutesAsync(SiteSettings s, CancellationToken ct)
    {
        if (s.HomeKingdomId is not { } kid)
            return 1440;
        try
        {
            if (await store.GetAsync(new KvkScoresResource(kid).Key, ct).ConfigureAwait(false) is not { } copy)
                return 1440;
            var scores = JsonSerializer.Deserialize<KvkScoresDto>(copy.Json, MightPulseJson.Options);
            var lengths = (scores?.Days ?? [])
                .Where(d => d.BeginTs is not null && d.EndTs is not null && d.EndTs > d.BeginTs)
                .Select(d => (d.EndTs!.Value - d.BeginTs!.Value) / 60.0)
                .ToList();
            return lengths.Count == 0 ? 1440 : Math.Clamp(lengths.Average(), 1, 1440);
        }
        catch (JsonException)
        {
            return 1440;
        }
    }
}
