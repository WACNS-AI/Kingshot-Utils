using Kingshot_Utils.Components;

namespace Kingshot_Utils.Features.Home;

/// <summary>What a briefing card is about (S9 section 6.3). Q2 adds kinds by adding a source.</summary>
public enum BriefKind
{
    Kvk,
    Lineup,
    Codes,
    Signup,
    Event,
    Target,
    Verify,
}

/// <summary>One thing that may become a card. <see cref="Key"/> is stable ("kvk:241:7:3", "lineup:evt:812"); <see cref="ScheduleKey"/> is the schedule item it comes from, used to drop duplicates.</summary>
/// <param name="DeadlineUtc">Start, close, expiry or end; null when nothing is due.</param>
/// <param name="Live">Happening now.</param>
/// <param name="Personal">Names something of mine: my slot, my codes, my waitlist place.</param>
public sealed record BriefCandidate(
    string Key,
    BriefKind Kind,
    DateTimeOffset? DeadlineUtc,
    bool Live,
    bool Personal,
    string? ScheduleKey,
    KBriefCardVm Card
);

/// <summary>Every number the ranking uses, read from the settings catalog (<c>home.brief.*</c>); nothing here is a constant of the code.</summary>
public sealed record BriefingRules(
    IReadOnlyDictionary<BriefKind, double> Weight,
    IReadOnlyDictionary<BriefKind, double> HorizonHours,
    double LiveUrgency,
    double UrgencyBoost,
    double PersonalMultiplier,
    double MinScore,
    int MaxCards,
    int MaxPerKind,
    IReadOnlyList<BriefKind> KindOrder
)
{
    /// <summary>The catalog defaults, for tests and for a catalog that cannot be read.</summary>
    public static BriefingRules Default { get; } =
        new(
            new Dictionary<BriefKind, double>
            {
                [BriefKind.Kvk] = 90,
                [BriefKind.Lineup] = 80,
                [BriefKind.Codes] = 70,
                [BriefKind.Signup] = 60,
                [BriefKind.Event] = 50,
                [BriefKind.Target] = 35,
                [BriefKind.Verify] = 25,
            },
            new Dictionary<BriefKind, double>
            {
                [BriefKind.Kvk] = 24,
                [BriefKind.Lineup] = 24,
                [BriefKind.Codes] = 72,
                [BriefKind.Signup] = 48,
                [BriefKind.Event] = 6,
                [BriefKind.Target] = 24,
                [BriefKind.Verify] = 24,
            },
            2.5,
            1.0,
            1.25,
            20,
            4,
            2,
            Enum.GetValues<BriefKind>()
        );
}

/// <summary>How one candidate scored: the three factors, the score (null when dropped) and why it was dropped or cut. The admin "Card preview" lists these.</summary>
public sealed record BriefExplanation(BriefCandidate Candidate, double Weight, double Urgency, double Personal, double? Score, bool Kept, string Outcome);

/// <summary>Pure ranking: the same candidates, rules and time always give the same cards.</summary>
public static class BriefingRanker
{
    public const string OutcomeKept = "kept";
    public const string OutcomeOff = "off";
    public const string OutcomePast = "past";
    public const string OutcomeFar = "far";
    public const string OutcomeLow = "low";
    public const string OutcomeDuplicate = "duplicate";
    public const string OutcomeCut = "cut";
    public const string OutcomeKindCap = "kind-cap";

    /// <summary>The score of a candidate, or null when it is dropped (kind off, deadline past or beyond the horizon, score under the floor).</summary>
    public static double? Score(BriefCandidate c, BriefingRules r, DateTimeOffset now)
    {
        var p = Measure(c, r, now);
        return p.Drop is null ? p.Weight * p.Urgency * p.Personal : null;
    }

    public static IReadOnlyList<BriefCandidate> Rank(IEnumerable<BriefCandidate> all, BriefingRules r, DateTimeOffset now) =>
        Explain(all, r, now).Where(e => e.Kept).Select(e => e.Candidate).ToList();

    /// <summary>Every candidate with its factors and outcome; the kept ones come first, in card order.</summary>
    public static IReadOnlyList<BriefExplanation> Explain(IEnumerable<BriefCandidate> all, BriefingRules r, DateTimeOffset now)
    {
        var list = all.ToList();
        var duplicates = Duplicates(list);
        var rows = new List<(BriefCandidate C, Parts P, double? Score, string? Drop)>();
        foreach (var c in list)
        {
            var p = Measure(c, r, now);
            var drop = duplicates.Contains(c) ? OutcomeDuplicate : p.Drop;
            rows.Add((c, p, drop is null ? p.Weight * p.Urgency * p.Personal : null, drop));
        }

        var order = r.KindOrder.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
        int Position(BriefKind k) => order.TryGetValue(k, out var i) ? i : int.MaxValue;
        var ranked = rows
            .Where(x => x.Drop is null)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.C.DeadlineUtc is null ? 1 : 0)
            .ThenBy(x => x.C.DeadlineUtc)
            .ThenBy(x => Position(x.C.Kind))
            .ThenBy(x => x.C.Key, StringComparer.Ordinal)
            .ToList();

        var kept = new List<BriefExplanation>();
        var perKind = new Dictionary<BriefKind, int>();
        var cut = new List<BriefExplanation>();
        foreach (var x in ranked)
        {
            var n = perKind.GetValueOrDefault(x.C.Kind);
            if (kept.Count >= r.MaxCards)
                cut.Add(Row(x, false, OutcomeCut));
            else if (n >= r.MaxPerKind)
                cut.Add(Row(x, false, OutcomeKindCap));
            else
            {
                perKind[x.C.Kind] = n + 1;
                kept.Add(Row(x, true, OutcomeKept));
            }
        }

        var dropped = rows.Where(x => x.Drop is not null).Select(x => Row(x, false, x.Drop!));
        return kept.Concat(cut).Concat(dropped).ToList();

        static BriefExplanation Row((BriefCandidate C, Parts P, double? Score, string? Drop) x, bool keep, string outcome) =>
            new(x.C, x.P.Weight, x.P.Urgency, x.P.Personal, x.Score, keep, outcome);
    }

    /// <summary>A schedule item with my lineup card gets no sign-up or event card; one with a sign-up card gets no event card.</summary>
    private static HashSet<BriefCandidate> Duplicates(List<BriefCandidate> all)
    {
        var lineup = all.Where(c => c.Kind == BriefKind.Lineup && c.ScheduleKey is not null).Select(c => c.ScheduleKey!).ToHashSet(StringComparer.Ordinal);
        var signup = all.Where(c => c.Kind == BriefKind.Signup && c.ScheduleKey is not null).Select(c => c.ScheduleKey!).ToHashSet(StringComparer.Ordinal);
        return all
            .Where(c =>
                c.ScheduleKey is { } k
                && (
                    (c.Kind == BriefKind.Signup && lineup.Contains(k))
                    || (c.Kind == BriefKind.Event && (lineup.Contains(k) || signup.Contains(k)))
                )
            )
            .ToHashSet();
    }

    private readonly record struct Parts(double Weight, double Urgency, double Personal, string? Drop);

    private static Parts Make(double w, double u, double p, string? drop) => new(w, u, p, drop);

    private static Parts Measure(BriefCandidate c, BriefingRules r, DateTimeOffset now)
    {
        var w = r.Weight.GetValueOrDefault(c.Kind);
        var p = c.Personal ? r.PersonalMultiplier : 1;
        if (w <= 0)
            return Make(w, 1, p, OutcomeOff);
        double u;
        if (c.Live)
            u = r.LiveUrgency;
        else if (c.DeadlineUtc is not { } deadline)
            u = 1;
        else
        {
            var horizon = r.HorizonHours.GetValueOrDefault(c.Kind);
            var h = (deadline - now).TotalHours;
            if (h < 0)
                return Make(w, 1, p, OutcomePast);
            if (h > horizon)
                return Make(w, 1, p, OutcomeFar);
            u = 1 + r.UrgencyBoost * (1 - h / horizon);
        }

        return w * u * p < r.MinScore ? Make(w, u, p, OutcomeLow) : Make(w, u, p, null);
    }
}
