using System.Globalization;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>The kinds of change event and the two entity kinds (spec S4 §5.2, §6.1). The stored <c>kind</c> column holds these strings.</summary>
public static class ChangeKinds
{
    public const string Player = "player";
    public const string Alliance = "alliance";

    public const string PowerUp = "power_up";
    public const string PowerDown = "power_down";
    public const string KillsJump = "kills_jump";
    public const string TcUp = "tc_up";
    public const string Rename = "rename";
    public const string AllianceJoin = "alliance_join";
    public const string AllianceLeave = "alliance_leave";
    public const string AllianceMove = "alliance_move";
    public const string Transfer = "transfer";
    public const string MovedCity = "moved_city";

    public const string MemberJoined = "member_joined";
    public const string MemberLeft = "member_left";
    public const string MemberPromoted = "member_promoted";
    public const string MemberDemoted = "member_demoted";
    public const string AllianceRenamed = "alliance_renamed";
    public const string PowerSwing = "power_swing";

    public const int Info = 0;
    public const int Notable = 1;
    public const int Anomaly = 2;

    /// <summary>For <see cref="AllianceRenamed"/>: <c>Delta</c> is null when the tag changed and this value when only the name changed.</summary>
    public const long NameOnly = 1;
}

/// <summary>One detected change, ready to be written. <see cref="EntityId"/> is the uid or aid; <see cref="SubjectUid"/> the member an alliance event is about (0 for none).</summary>
public sealed record NewChange(
    string EntityKind,
    long EntityId,
    long SubjectUid,
    string Kind,
    DateOnly Day,
    DateOnly? PrevDay,
    int? Kid,
    int Severity,
    string? From,
    string? To,
    long? Delta,
    decimal? Pct
);

/// <summary>A player's snapshot row with the previous row found by the keyset read (null columns when there is none).</summary>
public sealed class PlayerPair
{
    public long Uid { get; set; }
    public DateTime Day { get; set; }
    public long? GovernorId { get; set; }
    public string? Name { get; set; }
    public int? Kid { get; set; }
    public long? AllianceAid { get; set; }
    public string? AllianceTag { get; set; }
    public long? Power { get; set; }
    public long? Kills { get; set; }
    public int? TcLevel { get; set; }
    public uint? LocHash { get; set; }
    public DateTime RecordedUtc { get; set; }
    public DateTime? PrevDay { get; set; }
    public string? PrevName { get; set; }
    public int? PrevKid { get; set; }
    public long? PrevAllianceAid { get; set; }
    public string? PrevAllianceTag { get; set; }
    public long? PrevPower { get; set; }
    public long? PrevKills { get; set; }
    public int? PrevTcLevel { get; set; }
    public uint? PrevLocHash { get; set; }
}

/// <summary>An alliance's snapshot row with the previous one (null columns when there is none).</summary>
public sealed class AlliancePair
{
    public long Aid { get; set; }
    public DateTime Day { get; set; }
    public int Kid { get; set; }
    public string? Tag { get; set; }
    public string? Name { get; set; }
    public long? Power { get; set; }
    public DateTime RecordedUtc { get; set; }
    public DateTime? PrevDay { get; set; }
    public string? PrevTag { get; set; }
    public string? PrevName { get; set; }
    public long? PrevPower { get; set; }
}

/// <summary>
/// The detection rules, pure (no I/O, no clock): a pair of consecutive stored rows in, the events out. Every threshold arrives in
/// <see cref="ChangeOptions"/>. A pair whose gap is above <c>changes.max_gap_days</c> produces nothing of any kind.
/// </summary>
public static class ChangeDetector
{
    private static DateOnly D(DateTime d) => DateOnly.FromDateTime(d);

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>pct = delta / prev x 100 to two decimals; null when prev is not positive. Clamped to the DECIMAL(8,2) column.</summary>
    public static decimal? Pct(long prev, long cur)
    {
        if (prev <= 0)
            return null;
        var pct = Math.Round((decimal)(cur - prev) / prev * 100m, 2, MidpointRounding.AwayFromZero);
        return Math.Clamp(pct, -999999.99m, 999999.99m);
    }

    public static IReadOnlyList<NewChange> ForPlayer(PlayerPair p, ChangeOptions o)
    {
        var events = new List<NewChange>();
        if (p.PrevDay is not { } prevDate)
            return events; // the first row ever seen of a player produces nothing
        var day = D(p.Day);
        var prevDay = D(prevDate);
        var gap = day.DayNumber - prevDay.DayNumber;
        if (gap < 1 || gap > o.MaxGapDays)
            return events;

        NewChange Make(string kind, int severity = ChangeKinds.Info, string? from = null, string? to = null, long? delta = null, decimal? pct = null) =>
            new(ChangeKinds.Player, p.Uid, 0, kind, day, prevDay, p.Kid, severity, from, to, delta, pct);

        if (p.PrevPower is { } pp && p.Power is { } cp && pp > 0 && gap <= o.Anomaly.MaxGapDays && Pct(pp, cp) is { } pct)
        {
            var delta = cp - pp;
            if (Math.Abs(pct) >= o.PowerPct && Math.Abs(delta) >= o.PowerMin)
            {
                var severity = InsightMath.IsAnomalyPair(pp, cp, gap, o.Anomaly) != AnomalyKind.None ? ChangeKinds.Anomaly : ChangeKinds.Notable;
                events.Add(Make(delta > 0 ? ChangeKinds.PowerUp : ChangeKinds.PowerDown, severity, delta: delta, pct: pct));
            }
        }

        if (p.PrevKills is { } pk && p.Kills is { } ck && pk > 0 && gap <= o.Anomaly.MaxGapDays && Pct(pk, ck) is { } kp && kp >= o.KillsPct && ck - pk >= o.KillsMin)
            events.Add(Make(ChangeKinds.KillsJump, ChangeKinds.Notable, delta: ck - pk, pct: kp));

        if (p.PrevTcLevel is { } pt && p.TcLevel is { } ct && ct > pt)
            events.Add(Make(ChangeKinds.TcUp, ChangeKinds.Notable, N(pt), N(ct), ct - pt));

        if (!string.IsNullOrEmpty(p.PrevName) && !string.IsNullOrEmpty(p.Name) && !string.Equals(p.PrevName, p.Name, StringComparison.Ordinal))
            events.Add(Make(ChangeKinds.Rename, ChangeKinds.Notable, Cap(p.PrevName), Cap(p.Name)));

        if (p.PrevAllianceAid != p.AllianceAid)
        {
            var kind =
                p.PrevAllianceAid is null ? ChangeKinds.AllianceJoin
                : p.AllianceAid is null ? ChangeKinds.AllianceLeave
                : ChangeKinds.AllianceMove;
            events.Add(Make(kind, ChangeKinds.Notable, Cap(p.PrevAllianceTag), Cap(p.AllianceTag)));
        }

        if (p.PrevKid is { } pkid && p.Kid is { } ckid && pkid != ckid)
            events.Add(Make(ChangeKinds.Transfer, ChangeKinds.Notable, N(pkid), N(ckid)));

        if (p.PrevLocHash is { } pl && p.LocHash is { } cl && pl != cl)
            events.Add(Make(ChangeKinds.MovedCity));

        return events;
    }

    public static IReadOnlyList<NewChange> ForAlliance(AlliancePair a, ChangeOptions o)
    {
        var events = new List<NewChange>();
        if (a.PrevDay is not { } prevDate)
            return events;
        var day = D(a.Day);
        var prevDay = D(prevDate);
        var gap = day.DayNumber - prevDay.DayNumber;
        if (gap < 1 || gap > o.MaxGapDays)
            return events;

        var tagChanged = !string.IsNullOrEmpty(a.PrevTag) && !string.IsNullOrEmpty(a.Tag) && !string.Equals(a.PrevTag, a.Tag, StringComparison.Ordinal);
        var nameChanged = !string.IsNullOrEmpty(a.PrevName) && !string.IsNullOrEmpty(a.Name) && !string.Equals(a.PrevName, a.Name, StringComparison.Ordinal);
        if (tagChanged)
            events.Add(new(ChangeKinds.Alliance, a.Aid, 0, ChangeKinds.AllianceRenamed, day, prevDay, a.Kid, ChangeKinds.Notable, Cap(a.PrevTag), Cap(a.Tag), null, null));
        else if (nameChanged)
            events.Add(new(ChangeKinds.Alliance, a.Aid, 0, ChangeKinds.AllianceRenamed, day, prevDay, a.Kid, ChangeKinds.Notable, Cap(a.PrevName), Cap(a.Name), ChangeKinds.NameOnly, null));

        if (a.PrevPower is { } pp && a.Power is { } cp && pp > 0 && gap <= o.Anomaly.MaxGapDays && Pct(pp, cp) is { } pct)
        {
            var delta = cp - pp;
            if (Math.Abs(pct) >= o.AlliancePowerPct && Math.Abs(delta) >= o.AlliancePowerMin)
                events.Add(new(ChangeKinds.Alliance, a.Aid, 0, ChangeKinds.PowerSwing, day, prevDay, a.Kid, ChangeKinds.Notable, null, null, delta, pct));
        }

        return events;
    }

    /// <summary>
    /// Joins and leaves between two complete rosters, then promotions and demotions of the members on both days from their stored alliance
    /// rank (<paramref name="rankBefore"/> / <paramref name="rankAfter"/>, by uid). Opted-out members are dropped by the caller.
    /// </summary>
    public static IReadOnlyList<NewChange> ForRoster(
        long aid,
        int? kid,
        DateOnly day,
        DateOnly prevDay,
        IReadOnlySet<long> before,
        IReadOnlySet<long> after,
        IReadOnlyDictionary<long, int> rankBefore,
        IReadOnlyDictionary<long, int> rankAfter,
        IReadOnlyDictionary<long, string?> leftFor,
        ChangeOptions o
    )
    {
        var events = new List<NewChange>();
        var gap = day.DayNumber - prevDay.DayNumber;
        if (gap < 1 || gap > o.MaxGapDays)
            return events;
        foreach (var change in HistoryMath.RosterDiff(before, after))
        {
            events.Add(
                change.Joined
                    ? new(ChangeKinds.Alliance, aid, change.Uid, ChangeKinds.MemberJoined, day, prevDay, kid, ChangeKinds.Info, null, null, null, null)
                    : new(ChangeKinds.Alliance, aid, change.Uid, ChangeKinds.MemberLeft, day, prevDay, kid, ChangeKinds.Info, null, leftFor.GetValueOrDefault(change.Uid), null, null)
            );
        }

        foreach (var uid in after.Where(before.Contains).Order())
        {
            if (!rankBefore.TryGetValue(uid, out var from) || !rankAfter.TryGetValue(uid, out var to) || from == to)
                continue;
            events.Add(
                new(ChangeKinds.Alliance, aid, uid, to > from ? ChangeKinds.MemberPromoted : ChangeKinds.MemberDemoted, day, prevDay, kid, ChangeKinds.Info, N(from), N(to), to - from, null)
            );
        }

        return events;
    }

    private static string? Cap(string? s) => s is null ? null : s.Length <= 100 ? s : s[..100];
}
