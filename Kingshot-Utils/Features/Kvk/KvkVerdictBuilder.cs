using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>
/// Where the day names come from: the short theme name of a prep day (a <c>Kvk.Theme.*</c> resource key), or null when nothing is known
/// about that day. The game-data table of S2-7 is the real source; until it is wired in, the no-op default leaves the theme part out.
/// </summary>
public interface IKvkDayThemes
{
    string? ThemeKey(int day);
}

/// <summary>The default: no day names are known, so the verdict leaves the theme part out and invents nothing.</summary>
public sealed class NoKvkDayThemes : IKvkDayThemes
{
    public string? ThemeKey(int day) => null;
}

/// <summary>The four numbers the verdict reads from the settings catalog.</summary>
public sealed record KvkVerdictSettings(bool ShowTheme, bool ShowPace, int StaleMinutes, int MinElapsedPercent)
{
    public static KvkVerdictSettings Defaults { get; } = new(true, true, 30, 15);
}

/// <summary>The verdict line: its parts in reading order, whether one of them is an estimate, and the stored scores' time when they are stale.</summary>
public sealed record KvkVerdictVm(IReadOnlyList<Verdict> Parts, bool HasEstimate, DateTimeOffset? ScoresAsOf)
{
    public static KvkVerdictVm Empty { get; } = new([], false, null);

    public bool IsEmpty => Parts.Count == 0;
}

/// <summary>
/// The one sentence of the KvK page: "Prep: we lead 3-1 · today is Research day · need +2.1M points to win today" (spec S5 4.1.1). Pure and
/// free of I/O: the time, the day names and the settings are arguments, so the same stored scores always give the same line. Each part is a
/// <see cref="Verdict"/> made by <see cref="VerdictFactory"/>; the args are typed values the view formats in the visitor's culture.
/// </summary>
public static class KvkVerdictBuilder
{
    public const string TallyId = "kvk.tally";
    public const string ThemeId = "kvk.theme";
    public const string NeedId = "kvk.need";
    public const string PaceId = "kvk.pace";

    public static KvkVerdictVm Build(KvkVm kvk, DateTimeOffset now, Func<int, string?> themeKeyOfDay, KvkVerdictSettings s)
    {
        if (kvk.Bye || !kvk.ScoresAvailable || kvk.Days.Count == 0)
            return KvkVerdictVm.Empty;

        var days = kvk.Days;
        var ended = days.Where(d => d.Status == KvkDayStatus.Ended).ToList();
        var won = ended.Count(d => d.Outcome == KvkDayOutcome.Win);
        var lost = ended.Count(d => d.Outcome == KvkDayOutcome.Loss);
        var live = days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress);
        var next = days.Where(d => d.Status == KvkDayStatus.Soon && d.BeginIso is not null).OrderBy(d => d.Day).FirstOrDefault();
        var parts = new List<Verdict>();

        // The result is final only when the known outcomes decide it: every day's outcome is known, or one side already has more wins
        // than the other could reach with the days whose scores are unpublished. Otherwise the line says what is known so far.
        var unknown = ended.Count(d => d.Outcome == KvkDayOutcome.None);
        var decided = unknown == 0 || Math.Abs(won - lost) > unknown;
        if (ended.Count == days.Count && decided)
        {
            var key = won > lost ? "Kvk.Verdict.Finished.Won" : won < lost ? "Kvk.Verdict.Finished.Lost" : "Kvk.Verdict.Finished.Tied";
            var severity = won > lost ? VerdictSeverity.Good : won < lost ? VerdictSeverity.Warn : VerdictSeverity.Neutral;
            parts.Add(VerdictFactory.Create(TallyId, severity, key, Args(("w", won), ("l", lost)), 90));
            return new KvkVerdictVm(parts, false, null);
        }

        // 1. The tally. A tied day counts for neither side.
        var lead = InsightMath.Lead(won, lost);
        if (ended.Count - unknown > 0)
        {
            var daysLeft = days.Count - ended.Count;
            parts.Add(
                lead > 0
                    ? VerdictFactory.Create(TallyId, VerdictSeverity.Good, "Kvk.Verdict.Lead", Args(("w", won), ("l", lost)), 90)
                : lead < 0
                    ? VerdictFactory.Create(TallyId, -lead > daysLeft ? VerdictSeverity.Bad : VerdictSeverity.Warn, "Kvk.Verdict.Trail", Args(("w", won), ("l", lost)), 90)
                    : VerdictFactory.Create(TallyId, VerdictSeverity.Neutral, "Kvk.Verdict.Level", Args(("w", won), ("l", lost)), 90)
            );
        }
        else if (live is not null)
        {
            parts.Add(VerdictFactory.Create(TallyId, VerdictSeverity.Neutral, "Kvk.Verdict.Started", null, 90));
        }
        else if (next is not null && Until(next.BeginIso, now) is { } until)
        {
            parts.Add(VerdictFactory.Create(TallyId, VerdictSeverity.Neutral, "Kvk.Verdict.NotStarted", Args(("when", until)), 90));
        }

        // 2. The day theme: today's while a day is live, else the next day's. Left out when the day has no known name.
        if (s.ShowTheme)
        {
            if (live is not null && themeKeyOfDay(live.Day) is { Length: > 0 } todayKey)
            {
                parts.Add(VerdictFactory.Create(ThemeId, VerdictSeverity.Neutral, "Kvk.Verdict.Theme", Args(("theme", todayKey)), 80));
            }
            else if (live is null && ended.Count > 0 && next is not null && themeKeyOfDay(next.Day) is { Length: > 0 } nextKey && Until(next.BeginIso, now) is { } until)
            {
                parts.Add(
                    VerdictFactory.Create(ThemeId, VerdictSeverity.Neutral, "Kvk.Verdict.Next", Args(("numeral", next.Numeral), ("theme", nextKey), ("when", until)), 80)
                );
            }
        }

        var estimate = false;
        DateTimeOffset? asOf = null;
        if (live is { HomeScore: { } hs, OpponentScore: { } os })
        {
            // 3. Points to win today: a plain difference of two published numbers, so never an estimate.
            var need = InsightMath.PointsToWin(hs, os);
            parts.Add(
                need > 0
                    ? VerdictFactory.Create(NeedId, VerdictSeverity.Warn, "Kvk.Verdict.Need", Args(("points", need)), 70)
                    : VerdictFactory.Create(NeedId, VerdictSeverity.Good, "Kvk.Verdict.LeadingToday", Args(("points", hs - os)), 70)
            );

            var stale = kvk.UpdatedAt is { } updated && updated < now.AddMinutes(-s.StaleMinutes);
            if (stale)
                asOf = kvk.UpdatedAt;

            // 4. The pace estimate: only with fresh scores and once enough of the day has passed. Both sides are scaled by the same elapsed
            // fraction, so the projected leader can never differ from today's; the spec's "only when it disagrees" rule could never fire. The
            // part is shown whenever the projected finish is not a tie: it says how far the day would end, which "need +N" does not.
            if (s.ShowPace && !stale && kvk.UpdatedAt is not null && Elapsed(live, now) is { } fraction)
            {
                var homeFinal = InsightMath.PaceProjection(hs, fraction, s.MinElapsedPercent / 100.0);
                var oppFinal = InsightMath.PaceProjection(os, fraction, s.MinElapsedPercent / 100.0);
                if (homeFinal is { } hf && oppFinal is { } of && Math.Round(hf - of) != 0)
                {
                    var gap = (long)Math.Round(Math.Abs(hf - of));
                    parts.Add(
                        hf < of
                            ? VerdictFactory.Create(PaceId, VerdictSeverity.Warn, "Kvk.Verdict.Pace.Short", Args(("points", gap)), 60)
                            : VerdictFactory.Create(PaceId, VerdictSeverity.Good, "Kvk.Verdict.Pace.Ahead", Args(("points", gap)), 60)
                    );
                    estimate = true;
                }
            }
        }
        else if (live is not null && kvk.UpdatedAt is { } at && at < now.AddMinutes(-s.StaleMinutes))
        {
            asOf = at;
        }

        return new KvkVerdictVm(parts, estimate, asOf);
    }

    /// <summary>Whether the part is an estimate (carries the Estimate chip).</summary>
    public static bool IsEstimate(Verdict part) => part.Id == PaceId;

    /// <summary>How much of a day has passed, 0..1, from the day's own begin and end; null without both times or with an empty span.</summary>
    private static double? Elapsed(KvkDayVm day, DateTimeOffset now)
    {
        if (!TryParse(day.BeginIso, out var begin) || !TryParse(day.EndIso, out var end) || end <= begin)
            return null;
        return Math.Clamp((now - begin).TotalSeconds / (end - begin).TotalSeconds, 0, 1);
    }

    private static TimeSpan? Until(string? iso, DateTimeOffset now) => TryParse(iso, out var at) ? (at <= now ? TimeSpan.Zero : at - now) : null;

    private static bool TryParse(string? iso, out DateTimeOffset value) =>
        DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out value);

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);
}
