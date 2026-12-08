using System.Globalization;
using Kingshot_Utils.Features.Schedule;

namespace Kingshot_Utils.Features.Events;

/// <summary>
/// The old repeat rule: every <see cref="EveryDays"/> days at the time of day of <see cref="FirstUtc"/>, starting then. Kept as an adapter over
/// <see cref="Recurrence"/> (<see cref="ToRecurrence"/>) until every caller has moved.
/// </summary>
public sealed record RepeatRule(int EveryDays, DateTime FirstUtc)
{
    public Recurrence ToRecurrence() => Recurrence.EveryDaysUtc(EveryDays, FirstUtc);

    /// <summary>Every start in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>), in order.</summary>
    public IEnumerable<DateTime> Occurrences(DateTime fromUtc, DateTime toUtc)
    {
        if (EveryDays < 1 || toUtc <= fromUtc)
            yield break;
        var step = TimeSpan.FromDays(EveryDays);
        var first = DateTime.SpecifyKind(FirstUtc, DateTimeKind.Utc);
        var at = first;
        if (fromUtc > first)
        {
            var skipped = ((fromUtc - first).Ticks + step.Ticks - 1) / step.Ticks;
            at = first + TimeSpan.FromTicks(step.Ticks * skipped);
        }

        for (; at < toUtc; at += step)
            yield return at;
    }
}

/// <summary>
/// A kind of event the owner defines in admin: its names per language, whether it has teams and rows, its cap and
/// deadline, the questions members answer, and an optional repeat rule. Nothing here is a game rule; all of it is data.
/// </summary>
public sealed record EventType(
    long Id,
    string Slug,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, string> Descriptions,
    bool Enabled,
    int SortOrder,
    bool HasTeams,
    int Teams,
    int RowsPerTeam,
    int RowSize,
    int MaxSignups,
    int DeadlineMinutes,
    int DurationMinutes,
    bool AskAvailability,
    bool AskTroopType,
    bool AskTroopTier,
    int TroopTierMax,
    bool AskTruegold,
    int TruegoldMax,
    bool AskNote,
    Recurrence? Recurrence,
    bool WaitlistEnabled = true,
    int WaitlistMax = 20
)
{
    /// <summary>The adapter view of <see cref="Recurrence"/> for callers that have not moved: set only for the old shape (every N days, UTC, no end).</summary>
    public RepeatRule? Repeat => Recurrence is { IsLegacyShape: true } r ? new RepeatRule(r.Every, r.FirstUtc) : null;

    public string Name(CultureInfo culture) => LocalizedText.Pick(Names, culture) ?? Slug;

    /// <summary>Whether a full event takes a waitlist: the type has a cap, the waitlist is on, and it is not limited to nothing.</summary>
    public bool WaitlistOn => MaxSignups > 0 && WaitlistEnabled;

    public string? Description(CultureInfo culture) => LocalizedText.Pick(Descriptions, culture);

    /// <summary>Players a lineup holds: a captain per team plus its rows. 0 for an event without teams.</summary>
    public int LineupCapacity => HasTeams ? Teams * (1 + RowsPerTeam * RowSize) : 0;
}

/// <summary>Owner-written text kept per language.</summary>
public static class LocalizedText
{
    public const string Fallback = "en";

    /// <summary>The text for the culture's language, else English, else any; null when there is none.</summary>
    public static string? Pick(IReadOnlyDictionary<string, string> texts, CultureInfo culture)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        return Clean(texts.GetValueOrDefault(culture.Name))
            ?? Clean(texts.GetValueOrDefault(culture.TwoLetterISOLanguageName))
            ?? Clean(texts.GetValueOrDefault(Fallback))
            ?? texts.Values.Select(Clean).FirstOrDefault(v => v is not null);
    }
}
