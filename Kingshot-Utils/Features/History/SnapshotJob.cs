using System.Globalization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.History;

/// <summary>
/// Once per UTC day, from <see cref="SiteSettings.SnapshotHourUtc"/>, makes sure the tracked set has a snapshot for
/// today: the home alliance, watched alliances, then watched players and members who left the home or a watched alliance
/// within <see cref="SiteSettings.DepartedTrackDays"/>, in batches of <see cref="PlayerBatch.MaxIds"/>. Anything already
/// recorded today (passively, from a visitor's lookup) is skipped, and so is anything already tried today, so a tick
/// that stops at the background budget resumes where it left off, and what no key could take right now (this minute's requests are
/// used up, or the keys are resting after failures) is asked for again on the next tick. A finished day is remembered in
/// <c>crawl_state</c>, then history older than <see cref="SiteSettings.SnapshotRetentionDays"/> is pruned (0 keeps it).
/// </summary>
public sealed class SnapshotJob(
    IMightPulseRefresher refresher,
    StoredResourceStore store,
    HistoryStore history,
    WatchlistStore watchlist,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<SnapshotJob>? logger = null,
    ApiCallLog? callLog = null,
    Jobs.IJobLeadership? leadership = null,
    Accounts.GovernorLinkStore? links = null,
    Intel.Changes.ChangeStore? changes = null,
    ISettings? catalog = null,
    Intel.Targets.TargetStore? targets = null,
    IServiceScopeFactory? scopes = null,
    Intel.Targets.TargetAlertMatcher? alerts = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private readonly HashSet<string> _tried = new(StringComparer.Ordinal);
    private DateOnly? _triedDay;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Jobs.JobLoop.RunAsync("snapshot", Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var utc = now.UtcDateTime;
        var today = DateOnly.FromDateTime(utc);
        if (!s.SnapshotJobEnabled || utc.Hour < s.SnapshotHourUtc)
            return;
        if (await history.LastJobDayAsync(ct).ConfigureAwait(false) is { } last && last >= today)
            return;
        if (_triedDay != today)
        {
            _tried.Clear();
            _triedDay = today;
        }

        using var activity = Diagnostics.Telemetry.StartRoot("SnapshotJob tick");
        using var source = ApiCallSource.Use(ApiCallSource.SnapshotJob);
        var entries = await watchlist.ListAsync(ct).ConfigureAwait(false);

        // Alliances: the home one, then the watched ones.
        var alliances = new List<(int Kid, string Tag, long? Aid)>();
        if (s.HomeKingdomId is { } homeKid && !string.IsNullOrWhiteSpace(s.HomeAllianceTag))
            alliances.Add((homeKid, s.HomeAllianceTag, null));
        foreach (var e in entries.Where(e => e.Kind == WatchKind.Alliance && e.Kid is not null && !string.IsNullOrEmpty(e.Tag)))
        {
            if (!alliances.Any(a => a.Kid == e.Kid && a.Tag == e.Tag))
                alliances.Add((e.Kid!.Value, e.Tag!, e.Aid));
        }

        // Members' targets join the set, most tracked first and capped (spec S4 §6.3). Only these are capped; everything above is always covered.
        // Alliances only members track are refreshed, but their departed members are not followed: that would add players beyond the caps.
        var targetOnly = new HashSet<(int, string)>();
        var targetPlayers = new List<Intel.Targets.TrackedEntity>();
        var targetKingdoms = new List<Intel.Targets.TrackedEntity>();
        if (targets is not null && catalog is not null)
        {
            foreach (
                var e in Intel.Targets.TargetSelection.Pick(
                    await targets.TrackedAsync(Intel.Targets.TargetKind.Alliance, ct).ConfigureAwait(false),
                    catalog.Current(Intel.Targets.TargetSettings.TrackedAlliancesCap),
                    utc,
                    catalog.Current(Intel.Targets.TargetSettings.UnstoredGraceDays)
                )
            )
            {
                if (e.Kid is { } tk && e.Tag is { Length: > 0 } tt && !alliances.Any(a => a.Kid == tk && a.Tag == tt))
                {
                    alliances.Add((tk, tt, e.Aid));
                    targetOnly.Add((tk, tt));
                }
            }

            targetPlayers = Intel
                .Targets.TargetSelection.Pick(
                    await targets.TrackedAsync(Intel.Targets.TargetKind.Player, ct).ConfigureAwait(false),
                    catalog.Current(Intel.Targets.TargetSettings.TrackedPlayersCap),
                    utc,
                    catalog.Current(Intel.Targets.TargetSettings.UnstoredGraceDays)
                )
                .ToList();
            targetKingdoms = Intel
                .Targets.TargetSelection.Pick(
                    await targets.TrackedAsync(Intel.Targets.TargetKind.Kingdom, ct).ConfigureAwait(false),
                    catalog.Current(Intel.Targets.TargetSettings.TrackedKingdomsCap),
                    utc,
                    catalog.Current(Intel.Targets.TargetSettings.UnstoredGraceDays)
                )
                .ToList();
        }

        var trackedAids = new List<long>();
        foreach (var (kid, tag, knownAid) in alliances)
        {
            ct.ThrowIfCancellationRequested();
            var aid = knownAid ?? await history.AidOfAsync(kid, tag, ct).ConfigureAwait(false);
            var followDeparted = !targetOnly.Contains((kid, tag));
            if (aid is { } a && followDeparted)
                trackedAids.Add(a);
            var resource = new AllianceResource(kid, tag);
            if (_tried.Contains(resource.Key) || (aid is { } id && await history.HasAllianceDayAsync(id, today, ct).ConfigureAwait(false)))
                continue;
            if (await BudgetUsedUpAsync(s, ct).ConfigureAwait(false))
                return;
            if (!await ReadAsync(resource, ct).ConfigureAwait(false))
                return; // nothing more can be fetched right now: the next tick goes on from here

            if (aid is null && followDeparted && await history.AidOfAsync(kid, tag, ct).ConfigureAwait(false) is { } fetched)
                trackedAids.Add(fetched);
        }

        // Players: watched ones, linked ones ("Your player"), then members who left a tracked alliance within the follow window.
        var players = new List<(long GovernorId, long? Uid)>();
        foreach (var e in entries.Where(e => e.Kind == WatchKind.Player && e.GovernorId is not null))
            players.Add((e.GovernorId!.Value, e.Uid));
        foreach (var t in targetPlayers)
        {
            if (
                long.TryParse(t.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var targetGid)
                && players.All(p => p.GovernorId != targetGid)
            )
                players.Add((targetGid, t.Uid));
        }

        if (s.SnapshotLinkedPlayers && links is not null)
        {
            foreach (var linked in await links.AllGovernorIdsAsync(ct).ConfigureAwait(false))
            {
                if (
                    long.TryParse(linked, NumberStyles.None, CultureInfo.InvariantCulture, out var gid)
                    && players.All(p => p.GovernorId != gid)
                )
                    players.Add((gid, null));
            }
        }
        var departed = await DepartedAsync(trackedAids.Distinct().ToList(), today, s.DepartedTrackDays, ct).ConfigureAwait(false);
        var gids = await history.GovernorIdsOfAsync(departed, ct).ConfigureAwait(false);
        foreach (var uid in departed)
        {
            if (gids.TryGetValue(uid, out var gid) && players.All(p => p.GovernorId != gid))
                players.Add((gid, uid));
        }

        var due = new List<string>();
        foreach (var (gid, uid) in players)
        {
            var id = gid.ToString(CultureInfo.InvariantCulture);
            if (!_tried.Contains("player:" + id) && !await history.HasPlayerDayAsync(uid, gid, today, ct).ConfigureAwait(false))
                due.Add(id);
        }

        var waiting = false;
        foreach (var chunk in due.Chunk(PlayerBatch.MaxIds))
        {
            ct.ThrowIfCancellationRequested();
            if (await BudgetUsedUpAsync(s, ct).ConfigureAwait(false))
                return;
            foreach (var id in chunk)
                _tried.Add("player:" + id);
            try
            {
                var sent = await PlayerBatch.RefreshAsync(refresher, store, chunk, now, ct, logger).ConfigureAwait(false);
                if (sent.NotSent.Count > 0)
                {
                    foreach (var id in sent.NotSent)
                        _tried.Remove("player:" + id);
                    waiting = true;
                    break; // the other lists would most likely fare the same
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Snapshot of a batch of {Count} players failed", chunk.Length);
            }
        }

        // Kingdoms: the home kingdom, its KvK opponent, then the kingdoms members track. One kingdom read stores the kingdom's snapshot and its boards.
        var kingdoms = new List<int>();
        if (s.HomeKingdomId is { } homeKingdom)
        {
            kingdoms.Add(homeKingdom);
            if (targets is not null && await OpponentOfAsync(homeKingdom, ct).ConfigureAwait(false) is { } opponent && opponent != homeKingdom)
                kingdoms.Add(opponent);
        }
        foreach (var t in targetKingdoms)
        {
            if (t.Kid is { } kk && !kingdoms.Contains(kk))
                kingdoms.Add(kk);
        }

        foreach (var kingdom in kingdoms.Where(_ => targets is not null))
        {
            ct.ThrowIfCancellationRequested();
            var resource = new KingdomResource(kingdom);
            if (_tried.Contains(resource.Key) || await history.HasKingdomDayAsync(kingdom, today, ct).ConfigureAwait(false))
                continue;
            if (await BudgetUsedUpAsync(s, ct).ConfigureAwait(false))
                return;
            if (!await ReadAsync(resource, ct).ConfigureAwait(false))
            {
                waiting = true;
                break;
            }
        }

        if (waiting)
            return; // the day is not finished: the next tick asks for what is left
        await ScanKingdomAlertsAsync(today, ct).ConfigureAwait(false);
        await history.SetLastJobDayAsync(today, now, ct).ConfigureAwait(false);
        if (s.SnapshotRetentionDays > 0)
        {
            var pruned = await history.PruneAsync(today.AddDays(-s.SnapshotRetentionDays), ct).ConfigureAwait(false);
            if (pruned > 0)
                logger?.LogInformation("Pruned {Rows} history rows older than {Days} days", pruned, s.SnapshotRetentionDays);
        }

        await PruneAlertsAsync(today, ct).ConfigureAwait(false);

        // The change feed keeps its own, longer window (changes.keep_days), pruned in batches so a large first prune holds no long lock.
        if (changes is not null && catalog is not null)
        {
            var keep = catalog.Current(Intel.Changes.ChangeSettings.KeepDays);
            var prunedEvents = await changes.PruneAsync(today.AddDays(-keep), 5000, ct).ConfigureAwait(false);
            if (prunedEvents > 0)
                logger?.LogInformation("Pruned {Rows} change events older than {Days} days", prunedEvents, keep);
        }
    }

    /// <summary>
    /// Reads one resource and marks it tried for today. False when this minute's requests are used up or every key is resting after
    /// failures: nothing was read, and it stays to be asked for on the next tick.
    /// </summary>
    private async Task<bool> ReadAsync(MightPulseResource resource, CancellationToken ct)
    {
        _tried.Add(resource.Key);
        try
        {
            var result = await refresher.RefreshAsync(resource, CallPriority.Background, null, ct).ConfigureAwait(false);
            if (!ResilientMightPulseClient.CanRetrySoon(result))
                return true;
            _tried.Remove(resource.Key);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Snapshot of {ResourceKey} failed", resource.Key);
            return true;
        }
    }

    /// <summary>After the kingdom step: members who track a kingdom get an alert when its power moved by their percent or more (spec S4 §6.3). A failure is logged, never stops the day.</summary>
    private async Task ScanKingdomAlertsAsync(DateOnly today, CancellationToken ct)
    {
        if (alerts is null)
            return;
        try
        {
            var raised = await alerts.ScanKingdomsAsync(today, ct).ConfigureAwait(false);
            if (raised > 0)
                logger?.LogInformation("Raised {Count} kingdom power alerts", raised);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The kingdom power alert check failed");
        }
    }

    /// <summary>The home kingdom's current KvK opponent from stored pairings (no API call), or null. The opponent service is scoped, so it is read in a scope.</summary>
    private async Task<int?> OpponentOfAsync(int kid, CancellationToken ct)
    {
        if (scopes is null)
            return null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var opponent = scope.ServiceProvider.GetService<Kvk.Dossier.IKvkOpponent>();
            return opponent is null ? null : (await opponent.ForAsync(kid, ct).ConfigureAwait(false))?.OpponentKid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The KvK opponent of {Kid} could not be read", kid);
            return null;
        }
    }

    /// <summary>Alerts older than <c>targets.alerts_keep_days</c> go, in batches so a large first prune holds no long lock.</summary>
    private async Task PruneAlertsAsync(DateOnly today, CancellationToken ct)
    {
        if (targets is null || catalog is null)
            return;
        var before = today.AddDays(-catalog.Current(Intel.Targets.TargetSettings.AlertsKeepDays)).ToDateTime(TimeOnly.MinValue);
        int removed,
            total = 0;
        do
        {
            removed = await targets.PruneAlertsAsync(before, 5000, ct).ConfigureAwait(false);
            total += removed;
        } while (removed >= 5000 && !ct.IsCancellationRequested);

        if (total > 0)
            logger?.LogInformation("Pruned {Rows} target alerts older than {Cut}", total, before);
    }

    /// <summary>Members of an earlier complete roster in the window who are not in the latest one.</summary>
    private async Task<IReadOnlyList<long>> DepartedAsync(IReadOnlyList<long> aids, DateOnly today, int days, CancellationToken ct)
    {
        var departed = new HashSet<long>();
        if (days <= 0)
            return [];
        foreach (var aid in aids)
        {
            var rosters = await history.RosterDaysAsync(aid, today.AddDays(-days), ct).ConfigureAwait(false);
            if (rosters.Count < 2)
                continue;
            var latest = rosters[^1].Members;
            foreach (var (_, members) in rosters.Take(rosters.Count - 1))
                departed.UnionWith(members.Where(u => !latest.Contains(u)));
        }

        return departed.Order().ToList();
    }

    private async Task<bool> BudgetUsedUpAsync(SiteSettings s, CancellationToken ct)
    {
        if (
            callLog is null
            || await callLog.CallsTodayAsync(ApiCallSource.Background, ct).ConfigureAwait(false) < s.BackgroundMaxCallsPerDay
        )
            return false;
        logger?.LogInformation("The background daily budget ({Budget}) is used up; the snapshot job waits", s.BackgroundMaxCallsPerDay);
        return true;
    }
}
