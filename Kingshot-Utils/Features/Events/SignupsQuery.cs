using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Events;

/// <summary>What a list or a card needs to know about one event's sign-ups. <see cref="InCount"/> counts places taken; <see cref="WaitlistAllowed"/> says a full event still takes a waiting entry.</summary>
public sealed record SignupSummary(
    long EventId,
    int InCount,
    int WaitCount,
    int? Cap,
    bool Open,
    bool WaitlistAllowed,
    SignupState? Mine,
    int? MyWaitlistPosition
);

/// <summary>My place in the published lineup. The labels are ready to show.</summary>
/// <param name="TeamLabel">"Team 2", or "Bench" when <see cref="Team"/> is 0.</param>
/// <param name="RowLabel">The row number, or "Captain" for a captain (row 0); empty on the bench.</param>
public sealed record MySlot(int Team, int Row, bool Captain, bool Bench, string TeamLabel, string RowLabel);

/// <param name="Slot">Null until the owner publishes the lineup, or when the event has no teams or the member has no slot.</param>
public sealed record MySignup(Signup Signup, EventInstance Event, EventType Type, int? WaitlistPosition, MySlot? Slot);

/// <summary>
/// The sign-ups as one visitor sees them: the schedule's buttons, Home's "my next sign-up" and lineup cards, My sign-ups.
/// "Mine" is an entry bound to the account, or one of the linked player when that player is verified (an unverified link does
/// not claim old entries that merely carry the same governor ID).
/// </summary>
public interface ISignupsQuery
{
    /// <summary>One summary per event that exists; <paramref name="me"/> only decides <see cref="SignupSummary.Mine"/>.</summary>
    Task<IReadOnlyDictionary<long, SignupSummary>> SummariesAsync(IEnumerable<long> eventIds, MeContext me, CancellationToken ct = default);

    /// <summary>One page of my entries: events that have not ended (soonest first), or the ones that ended within <c>events.my_past_days</c> (newest first).</summary>
    Task<Paged<MySignup>> MineAsync(MeContext me, bool past, PageRequest page, CancellationToken ct = default);

    /// <summary>The IDs of events starting in [fromUtc, toUtc) that I am signed up for.</summary>
    Task<IReadOnlySet<long>> MyEventIdsAsync(MeContext me, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);
}

public sealed class SignupsQuery(
    IMySqlDb db,
    EventStore events,
    EventTypeStore types,
    SignupService signups,
    ISettings catalog,
    IStringLocalizer<SharedResource> text,
    TimeProvider time
) : ISignupsQuery
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The SQL condition (on table alias <c>s</c>) and arguments for "an entry of mine"; null when I can own none.</summary>
    internal static (string Where, DynamicParameters Args)? MineClause(MeContext me)
    {
        var parts = new List<string>();
        var args = new DynamicParameters();
        if (me.UserId is { } uid)
        {
            parts.Add("s.user_id = @uid");
            args.Add("uid", uid);
        }

        if (me.Level == VerificationLevel.Verified && me.Governor is { } g)
        {
            parts.Add("s.governor_id = @gid");
            args.Add("gid", g.GovernorId);
        }

        return parts.Count == 0 ? null : ("(" + string.Join(" OR ", parts) + ")", args);
    }

    public async Task<IReadOnlyDictionary<long, SignupSummary>> SummariesAsync(
        IEnumerable<long> eventIds,
        MeContext me,
        CancellationToken ct = default
    )
    {
        var ids = eventIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, SignupSummary>();
        var found = await events.GetManyAsync(ids, ct);
        var allTypes = (await types.AllAsync(ct)).ToDictionary(t => t.Id);
        var counts = await signups.CountsAsync(ids, ct);
        // My entry per event (both states: a waiting entry is still mine); a place wins over a waiting entry.
        var mine = new Dictionary<long, (SignupState State, long Id)>();
        if (MineClause(me) is { } clause)
        {
            clause.Args.Add("ids", ids);
            var rows = await db.QueryAsync<(long EventId, string State, long Id)>(
                $"SELECT s.event_id AS EventId, s.state AS State, s.id AS Id /* both states */ FROM event_signups s WHERE s.event_id IN @ids AND {clause.Where} ORDER BY s.state = 'in' DESC, s.id",
                clause.Args,
                ct: ct
            );
            foreach (var r in rows)
                mine.TryAdd(r.EventId, (r.State == "waitlist" ? SignupState.Waitlist : SignupState.In, r.Id));
        }

        var now = Now;
        var result = new Dictionary<long, SignupSummary>();
        foreach (var ev in found)
        {
            allTypes.TryGetValue(ev.TypeId, out var type);
            var count = counts.GetValueOrDefault(ev.Id) ?? new SignupCounts(0, 0);
            var has = mine.TryGetValue(ev.Id, out var entry);
            var roomToWait = type is { WaitlistOn: true } && (type.WaitlistMax == 0 || count.Waiting < type.WaitlistMax);
            result[ev.Id] = new SignupSummary(
                ev.Id,
                (int)count.In,
                (int)count.Waiting,
                type is { MaxSignups: > 0 } ? type.MaxSignups : null,
                type is { Enabled: true } && ev.IsOpen(now),
                roomToWait,
                has ? entry.State : null,
                has && entry.State == SignupState.Waitlist ? await signups.WaitlistPositionAsync(entry.Id, ct) : null
            );
        }

        return result;
    }

    public async Task<Paged<MySignup>> MineAsync(MeContext me, bool past, PageRequest page, CancellationToken ct = default)
    {
        if (MineClause(me) is not { } clause)
            return Paged<MySignup>.Of([], 0, page);
        var now = Now;
        var days = await catalog.GetAsync(EventSettings.MyPastDays, ct);
        clause.Args.Add("now", now);
        clause.Args.Add("since", now.AddDays(-days));
        var where = "e.cancelled = FALSE AND " + clause.Where + (past ? " AND e.ends_utc <= @now AND e.ends_utc > @since" : " AND e.ends_utc > @now");
        var from = "/* both states */ FROM event_signups s JOIN events e ON e.id = s.event_id WHERE " + where;
        var total = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) " + from, clause.Args, ct);
        page = page.ClampTo(total);
        clause.Args.Add("Size", page.Size);
        clause.Args.Add("Offset", page.Offset);
        var order = past ? "e.starts_utc DESC, e.id DESC, s.id DESC" : "e.starts_utc, e.id, s.id";
        var ids = (await db.QueryAsync<long>($"SELECT s.id {from} ORDER BY {order} LIMIT @Size OFFSET @Offset", clause.Args, ct: ct)).ToList();
        if (ids.Count == 0)
            return Paged<MySignup>.Of([], total, page);

        var rows = new Dictionary<long, Signup>();
        foreach (var id in ids)
            if (await signups.GetAsync(id, ct) is { } row)
                rows[id] = row;
        var evs = (await events.GetManyAsync(rows.Values.Select(r => r.EventId), ct)).ToDictionary(e => e.Id);
        var allTypes = (await types.AllAsync(ct)).ToDictionary(t => t.Id);

        var items = new List<MySignup>();
        foreach (var id in ids)
        {
            if (!rows.TryGetValue(id, out var row) || !evs.TryGetValue(row.EventId, out var ev) || !allTypes.TryGetValue(ev.TypeId, out var type))
                continue;
            var position = row.State == SignupState.Waitlist ? await signups.WaitlistPositionAsync(row.Id, ct) : (int?)null;
            items.Add(new MySignup(row, ev, type, position, row.State == SignupState.In ? await SlotAsync(ev, type, row.GovernorId, ct) : null));
        }

        return Paged<MySignup>.Of(items, total, page);
    }

    public async Task<IReadOnlySet<long>> MyEventIdsAsync(MeContext me, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        if (MineClause(me) is not { } clause)
            return new HashSet<long>();
        clause.Args.Add("fromUtc", fromUtc);
        clause.Args.Add("toUtc", toUtc);
        var ids = await db.QueryAsync<long>(
            "SELECT DISTINCT s.event_id /* both states */ FROM event_signups s JOIN events e ON e.id = s.event_id "
                + $"WHERE e.cancelled = FALSE AND e.starts_utc >= @fromUtc AND e.starts_utc < @toUtc AND {clause.Where}",
            clause.Args,
            ct: ct
        );
        return ids.ToHashSet();
    }

    private sealed class SlotRow
    {
        public int Team { get; set; }
        public int RowNo { get; set; }
        public bool Captain { get; set; }
    }

    /// <summary>The member's place in the published lineup, with labels in the current culture.</summary>
    private async Task<MySlot?> SlotAsync(EventInstance ev, EventType type, string governorId, CancellationToken ct)
    {
        if (ev.LineupPublishedUtc is null || !type.HasTeams)
            return null;
        var slot = (
            await db.QueryAsync<SlotRow>(
                "SELECT team AS Team, row_no AS RowNo, captain AS Captain FROM event_lineup_slots WHERE event_id = @eventId AND governor_id = @governorId",
                new { eventId = ev.Id, governorId },
                ct: ct
            )
        ).FirstOrDefault();
        if (slot is null)
            return null;
        return Describe(type, slot.Team, slot.RowNo, slot.Captain);
    }

    internal MySlot Describe(EventType type, int team, int row, bool captain)
    {
        var placed = team >= 1 && team <= type.Teams && (captain || (row >= 1 && row <= type.RowsPerTeam));
        if (!placed)
            return new MySlot(0, 0, false, true, text["Lineup.Bench"].Value, "");
        return new MySlot(
            team,
            captain ? 0 : row,
            captain,
            false,
            string.Format(System.Globalization.CultureInfo.CurrentCulture, text["Lineup.Team"].Value, team),
            captain ? text["Lineup.Captain"].Value : row.ToString(System.Globalization.CultureInfo.CurrentCulture)
        );
    }
}
