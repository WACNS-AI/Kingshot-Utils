using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// Turns stored changes into members' alerts (spec S4 §6.3). Handles <see cref="ChangeEventRecorded"/> (one query for the targets of an entity, and only
/// when the in-memory tracked set says someone follows it), keeps that set fresh on <see cref="TargetAdded"/> / <see cref="TargetRemoved"/> and every
/// <c>targets.tracked_cache_seconds</c>, and checks kingdom power moves from the daily snapshots after the snapshot job's kingdom step.
/// Every alert is stored; <see cref="TargetAlertRaised"/> (the push) follows only while the member is under <c>targets.alerts_per_user_per_day</c>
/// and, for roster changes, under <c>targets.alert_roster_max_per_day</c> for that alliance and day. Opted-out players never alert.
/// </summary>
public sealed class TargetAlertMatcher(
    TargetAlertStore store,
    ChangeStore changes,
    HistoryStore history,
    IPlayerPrivacy privacy,
    ISettings settings,
    IDomainEventPublisher events,
    TimeProvider time,
    ILogger<TargetAlertMatcher>? logger = null
) : IDomainEventHandler<ChangeEventRecorded>, IDomainEventHandler<TargetAdded>, IDomainEventHandler<TargetRemoved>
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AlertTracked _tracked = AlertTracked.Empty;
    private DateTimeOffset _loaded = DateTimeOffset.MinValue;
    private volatile bool _dirty = true;

    /// <summary>Forget the tracked set: the next event reads it again (a target was added, removed or had its alerts switched).</summary>
    public void Invalidate() => _dirty = true;

    public Task HandleAsync(TargetAdded e, CancellationToken ct)
    {
        Invalidate();
        return Task.CompletedTask;
    }

    public Task HandleAsync(TargetRemoved e, CancellationToken ct)
    {
        Invalidate();
        return Task.CompletedTask;
    }

    private async Task<AlertTracked> TrackedAsync(CancellationToken ct)
    {
        var ttl = TimeSpan.FromSeconds(await settings.GetAsync(TargetSettings.TrackedCacheSeconds, ct).ConfigureAwait(false));
        var now = time.GetUtcNow();
        if (!_dirty && now - _loaded < ttl)
            return _tracked;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_dirty || now - _loaded >= ttl)
            {
                _dirty = false; // cleared first: a target added while the query runs sets it again
                _tracked = await store.TrackedAsync(ct).ConfigureAwait(false);
                _loaded = now;
            }

            return _tracked;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task HandleAsync(ChangeEventRecorded e, CancellationToken ct)
    {
        if (TargetAlertKinds.OfEvent(e.Kind) == 0)
            return;
        var tracked = await TrackedAsync(ct).ConfigureAwait(false);
        var possible = e.EntityKind == ChangeKinds.Player
            ? tracked.Uids.Contains(e.EntityId) || (e.Kind == ChangeKinds.Transfer && tracked.Kids.Count > 0)
            : e.EntityKind == ChangeKinds.Alliance && tracked.Aids.Contains(e.EntityId);
        if (!possible)
            return;
        if (await changes.ByIdAsync(e.Id, ct).ConfigureAwait(false) is not { } row)
            return;
        if ((row.EntityKind == ChangeKinds.Player && await HiddenAsync(row.EntityId, ct).ConfigureAwait(false)) || await HiddenAsync(row.SubjectUid, ct).ConfigureAwait(false))
            return;

        var pctDefault = await settings.GetAsync(TargetSettings.AlertPctDefault, ct).ConfigureAwait(false);
        var minPower = await settings.GetAsync(TargetSettings.AlertMinPower, ct).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var target in await store.ForEventAsync(row.EntityKind, row.EntityId, TargetAlertRules.Kingdom(row.ValueFrom), TargetAlertRules.Kingdom(row.ValueTo), ct).ConfigureAwait(false))
        {
            var kind = TargetAlertRules.Evaluate(target, row, pctDefault, minPower);
            if (kind == 0 || !await store.InsertEventAlertAsync(target.UserId, target.Id, row.Id, now, ct).ConfigureAwait(false))
                continue;
            var rosterDay = kind == TargetAlertKinds.Roster ? DateOnly.FromDateTime(row.Day) : (DateOnly?)null;
            await RaiseAsync(target, row.Id, kind, rosterDay, now, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The daily kingdom power check: for each alert-enabled kingdom target, every pair of consecutive snapshots whose later day is within the last
    /// <c>targets.alert_kingdom_days</c> days (a snapshot stored late is still seen) and at most <c>changes.max_gap_days</c> apart. One alert per target and day.
    /// </summary>
    public async Task<int> ScanKingdomsAsync(DateOnly today, CancellationToken ct)
    {
        var targets = await store.KingdomTargetsAsync(ct).ConfigureAwait(false);
        if (targets.Count == 0)
            return 0;
        var days = await settings.GetAsync(TargetSettings.AlertKingdomDays, ct).ConfigureAwait(false);
        var maxGap = await settings.GetAsync(ChangeSettings.MaxGapDays, ct).ConfigureAwait(false);
        var pctDefault = await settings.GetAsync(TargetSettings.AlertPctDefault, ct).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        var raised = 0;
        foreach (var group in targets.Where(t => t.Kid is not null).GroupBy(t => t.Kid!.Value))
        {
            var series = await history.KingdomAsync(group.Key, today.AddDays(-(days + maxGap)), ct).ConfigureAwait(false);
            for (var i = 1; i < series.Count; i++)
            {
                var (prev, cur) = (series[i - 1], series[i]);
                if (cur.Day < today.AddDays(-days) || cur.Day.DayNumber - prev.Day.DayNumber > maxGap)
                    continue;
                if (prev.Power is not { } before || cur.Power is not { } after || TargetAlertRules.Pct(before, after) is not { } pct)
                    continue;
                var delta = after - before;
                foreach (var target in group)
                {
                    // A move from before the member began following the kingdom is not news to them (the scan looks back a few days).
                    if (target.CreatedUtc is { } followed && cur.Day < DateOnly.FromDateTime(followed))
                        continue;
                    var kind = TargetAlertRules.EvaluateKingdomMove(target, pct, pctDefault);
                    if (kind == 0 || !await store.InsertKingdomAlertAsync(target.UserId, target.Id, cur.Day, pct, delta, now, ct).ConfigureAwait(false))
                        continue;
                    raised++;
                    await RaiseAsync(target, null, kind, null, now, ct).ConfigureAwait(false);
                }
            }
        }

        return raised;
    }

    /// <summary>Publishes the push event unless the member is over their daily ceiling or the alliance's roster cap for that day.</summary>
    private async Task RaiseAsync(AlertTarget target, long? eventId, int kind, DateOnly? rosterDay, DateTime now, CancellationToken ct)
    {
        try
        {
            var ceiling = await settings.GetAsync(TargetSettings.AlertsPerUserPerDay, ct).ConfigureAwait(false);
            var rosterCap = await settings.GetAsync(TargetSettings.AlertRosterMaxPerDay, ct).ConfigureAwait(false);
            if (rosterDay is { } day && await store.RosterCountAsync(target.Id, day, ct).ConfigureAwait(false) > rosterCap)
                return;
            // Roster alerts past the cap are stored but never pushed, so they do not count against the member's daily ceiling.
            if (await store.CountPushedSinceAsync(target.UserId, now.Date, rosterCap, ct).ConfigureAwait(false) > ceiling)
                return;
            await events.PublishAsync(new TargetAlertRaised(target.UserId, target.Id, eventId, kind, target.Kind, target.Key, now), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Raising the alert of target {TargetId} failed", target.Id);
        }
    }

    private async Task<bool> HiddenAsync(long uid, CancellationToken ct) =>
        uid > 0 && await privacy.IsOptedOutAsync(new PlayerRef(null, uid.ToString(CultureInfo.InvariantCulture)), ct).ConfigureAwait(false);
}
