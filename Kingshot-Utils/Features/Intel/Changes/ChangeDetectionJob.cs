using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// Turns stored snapshots into <c>change_events</c> (spec S4 §6.1). Leader only, every <c>changes.job_minutes</c>, switched off by <c>changes.enabled</c>. It reads only
/// the rows whose write time (<c>recorded_utc</c>) is after a watermark kept in <c>crawl_state</c> (minus <c>changes.overlap_minutes</c>, so late commits are caught),
/// in keyset chunks of <c>changes.batch_rows</c>, at most <c>changes.max_chunks_per_tick</c> chunks a tick; the next tick carries on. Writes are idempotent, so
/// re-reading is harmless. SQL only: no MightPulse call and no quota. The first runs walk the whole stored history and back-fill the feed.
/// </summary>
public sealed class ChangeDetectionJob(
    ChangeStore store,
    ISettings settings,
    IPlayerPrivacy privacy,
    IDomainEventPublisher events,
    TimeProvider time,
    ILogger<ChangeDetectionJob>? logger = null,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private DateTimeOffset _nextDue = DateTimeOffset.MinValue;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync(JobNames.ChangeDetection, Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var o = ChangeOptions.From(settings);
        if (!o.Enabled)
        {
            if (jobStatus is not null)
                await jobStatus.SetStateAsync(JobNames.ChangeDetection, JobState.Off, null, null, ct).ConfigureAwait(false);
            return;
        }

        if (now < _nextDue)
        {
            if (jobStatus is not null)
                await jobStatus.HeartbeatAsync(JobNames.ChangeDetection, _nextDue, null, ct).ConfigureAwait(false);
            return;
        }

        _nextDue = now.AddMinutes(o.JobMinutes);
        if (jobStatus is not null)
            await jobStatus.StartedAsync(JobNames.ChangeDetection, ct).ConfigureAwait(false);
        try
        {
            using var activity = Diagnostics.Telemetry.StartRoot("ChangeDetectionJob tick");
            await DetectAsync(now, o, ct).ConfigureAwait(false);
            if (jobStatus is not null)
                await jobStatus.SucceededAsync(JobNames.ChangeDetection, _nextDue, null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Change detection failed; it will run again at the next due time");
            if (jobStatus is not null)
                await jobStatus.FailedAsync(JobNames.ChangeDetection, ex, _nextDue, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>One pass over players, alliances and rosters written since the watermarks. Returns how many events were new.</summary>
    internal async Task<int> DetectAsync(DateTimeOffset now, ChangeOptions o, CancellationToken ct)
    {
        var added = 0;
        var caughtUp = true;
        foreach (var (mark, step) in new (string, Func<Watermark, Task<(Watermark Next, int Rows, int New)>>)[]
        {
            (ChangeStore.PlayerMark, from => PlayersAsync(from, o, now, ct)),
            (ChangeStore.AllianceMark, from => AlliancesAsync(from, o, now, ct)),
            (ChangeStore.RosterMark, from => RostersAsync(from, o, now, ct)),
        })
        {
            var stored = await store.WatermarkAsync(mark, ct).ConfigureAwait(false);
            var best = stored ?? Watermark.Start;
            var cursor = best.CaughtUp ? Behind(best, o.OverlapMinutes) : best;
            var finished = false;
            for (var chunk = 0; chunk < o.MaxChunksPerTick; chunk++)
            {
                ct.ThrowIfCancellationRequested();
                var (next, rows, fresh) = await step(cursor).ConfigureAwait(false);
                added += fresh;
                if (rows > 0)
                {
                    cursor = next;
                    if (Compare(next, best) > 0)
                    {
                        best = next with { CaughtUp = false };
                        await store.SetWatermarkAsync(mark, best, now, ct).ConfigureAwait(false);
                    }
                }

                if (rows < o.BatchRows)
                {
                    finished = true;
                    break;
                }
            }

            if (finished != best.CaughtUp)
                await store.SetWatermarkAsync(mark, best with { CaughtUp = finished }, now, ct).ConfigureAwait(false);
            caughtUp &= finished;
        }

        if (caughtUp)
            await store.SetCaughtUpAsync(now, ct).ConfigureAwait(false);
        return added;
    }

    private static Watermark Behind(Watermark mark, int minutes) =>
        new(mark.RecordedUtc.AddMinutes(-minutes) is var t && t > Watermark.Start.RecordedUtc ? t : Watermark.Start.RecordedUtc, 0, Watermark.Start.Day);

    private static int Compare(Watermark a, Watermark b)
    {
        var c = a.RecordedUtc.CompareTo(b.RecordedUtc);
        if (c != 0)
            return c;
        c = a.Id.CompareTo(b.Id);
        return c != 0 ? c : a.Day.CompareTo(b.Day);
    }

    private static readonly IReadOnlySet<string> PlayerKinds = new HashSet<string>
    {
        ChangeKinds.PowerUp, ChangeKinds.PowerDown, ChangeKinds.KillsJump, ChangeKinds.TcUp, ChangeKinds.Rename,
        ChangeKinds.AllianceJoin, ChangeKinds.AllianceLeave, ChangeKinds.AllianceMove, ChangeKinds.Transfer, ChangeKinds.MovedCity,
    };

    private static readonly IReadOnlySet<string> AllianceKinds = new HashSet<string> { ChangeKinds.AllianceRenamed, ChangeKinds.PowerSwing };

    private static readonly IReadOnlySet<string> RosterKinds = new HashSet<string>
    {
        ChangeKinds.MemberJoined, ChangeKinds.MemberLeft, ChangeKinds.MemberPromoted, ChangeKinds.MemberDemoted,
    };

    private async Task<(Watermark, int, int)> PlayersAsync(Watermark from, ChangeOptions o, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await store.PlayerChunkAsync(from, o.BatchRows, o.MaxGapDays, ct).ConfigureAwait(false);
        if (rows.Count == 0)
            return (from, 0, 0);

        // A snapshot that arrives or is corrected also changes what its next day is compared with: re-judge each row's immediate successor too.
        var own = rows.Select(r => (r.Uid, r.Day)).ToHashSet();
        var all = rows.Concat((await store.PlayerSuccessorsAsync(rows, o.MaxGapDays, ct).ConfigureAwait(false)).Where(r => !own.Contains((r.Uid, r.Day)))).ToList();

        var changes = new List<NewChange>();
        var scopes = new List<(long, DateOnly)>();
        foreach (var row in all)
        {
            if (row.PrevDay is null)
                continue; // the first row of a player: nothing to compare, nothing to reconcile
            var gid = row.GovernorId?.ToString(CultureInfo.InvariantCulture);
            if (await privacy.IsOptedOutAsync(new PlayerRef(gid, row.Uid.ToString(CultureInfo.InvariantCulture)), ct).ConfigureAwait(false))
                continue;
            scopes.Add((row.Uid, DateOnly.FromDateTime(row.Day)));
            changes.AddRange(ChangeDetector.ForPlayer(row, o));
        }

        var last = rows[^1];
        var fresh = await WriteAsync(changes, now, ct).ConfigureAwait(false);
        await store.ReconcileAsync(ChangeKinds.Player, scopes, PlayerKinds, changes, ct).ConfigureAwait(false);
        return (new Watermark(DateTime.SpecifyKind(last.RecordedUtc, DateTimeKind.Utc), last.Uid, DateOnly.FromDateTime(last.Day)), rows.Count, fresh);
    }

    private async Task<(Watermark, int, int)> AlliancesAsync(Watermark from, ChangeOptions o, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await store.AllianceChunkAsync(from, o.BatchRows, o.MaxGapDays, ct).ConfigureAwait(false);
        if (rows.Count == 0)
            return (from, 0, 0);
        var own = rows.Select(r => (r.Aid, r.Day)).ToHashSet();
        var all = rows.Concat((await store.AllianceSuccessorsAsync(rows, o.MaxGapDays, ct).ConfigureAwait(false)).Where(r => !own.Contains((r.Aid, r.Day)))).ToList();
        var changes = all.SelectMany(r => ChangeDetector.ForAlliance(r, o)).ToList();
        var scopes = all.Where(r => r.PrevDay is not null).Select(r => (r.Aid, DateOnly.FromDateTime(r.Day))).ToList();
        var last = rows[^1];
        var fresh = await WriteAsync(changes, now, ct).ConfigureAwait(false);
        await store.ReconcileAsync(ChangeKinds.Alliance, scopes, AllianceKinds, changes, ct).ConfigureAwait(false);
        return (new Watermark(DateTime.SpecifyKind(last.RecordedUtc, DateTimeKind.Utc), last.Aid, DateOnly.FromDateTime(last.Day)), rows.Count, fresh);
    }

    private async Task<(Watermark, int, int)> RostersAsync(Watermark from, ChangeOptions o, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await store.RosterChunkAsync(from, o.BatchRows, ct).ConfigureAwait(false);
        if (rows.Count == 0)
            return (from, 0, 0);

        // The next complete roster is compared with this one, so a roster that arrives late makes its successor worth judging again.
        var all = rows.ToList();
        var seen = rows.Select(r => (r.Aid, r.Day)).ToHashSet();
        foreach (var roster in rows)
        {
            if (await store.NextRosterAsync(roster.Aid, DateOnly.FromDateTime(roster.Day), o.MaxGapDays, ct).ConfigureAwait(false) is { } next && seen.Add((next.Aid, next.Day)))
                all.Add(next);
        }

        var changes = new List<NewChange>();
        var scopes = new List<(long, DateOnly)>();
        foreach (var roster in all)
        {
            var day = DateOnly.FromDateTime(roster.Day);
            if (await store.PreviousRosterDayAsync(roster.Aid, day, o.MaxGapDays, ct).ConfigureAwait(false) is not { } prevDay)
                continue;
            scopes.Add((roster.Aid, day));
            var before = await store.RosterMembersAsync(roster.Aid, prevDay, ct).ConfigureAwait(false);
            var after = await store.RosterMembersAsync(roster.Aid, day, ct).ConfigureAwait(false);
            var leavers = before.Where(u => !after.Contains(u)).ToList();
            var found = ChangeDetector.ForRoster(
                roster.Aid,
                roster.Kid,
                day,
                prevDay,
                before,
                after,
                await store.RanksAsync(roster.Aid, prevDay, ct).ConfigureAwait(false),
                await store.RanksAsync(roster.Aid, day, ct).ConfigureAwait(false),
                leavers.Count == 0 ? new Dictionary<long, string?>() : await store.LeftForAsync(leavers, roster.Aid, day, ct).ConfigureAwait(false),
                o
            );
            var memo = new Dictionary<long, bool>();
            foreach (var change in found)
            {
                if (change.SubjectUid > 0)
                {
                    if (!memo.TryGetValue(change.SubjectUid, out var hidden))
                        memo[change.SubjectUid] = hidden = await privacy.IsOptedOutAsync(new PlayerRef(null, change.SubjectUid.ToString(CultureInfo.InvariantCulture)), ct).ConfigureAwait(false);
                    if (hidden)
                        continue;
                }

                changes.Add(change);
            }
        }

        var last = rows[^1];
        var fresh = await WriteAsync(changes, now, ct).ConfigureAwait(false);
        await store.ReconcileAsync(ChangeKinds.Alliance, scopes, RosterKinds, changes, ct).ConfigureAwait(false);
        return (new Watermark(DateTime.SpecifyKind(last.RecordedUtc, DateTimeKind.Utc), last.Aid, DateOnly.FromDateTime(last.Day)), rows.Count, fresh);
    }

    private async Task<int> WriteAsync(List<NewChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        if (changes.Count == 0)
            return 0;
        var fresh = await store.UpsertAsync(changes, now.UtcDateTime, ct).ConfigureAwait(false);
        foreach (var (id, c) in fresh)
        {
            try
            {
                await events.PublishAsync(new ChangeEventRecorded(id, c.EntityKind, c.EntityId, c.SubjectUid, c.Kind, c.Severity, now.UtcDateTime), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "A handler of ChangeEventRecorded {EventId} failed", id);
            }
        }

        return fresh.Count;
    }
}
