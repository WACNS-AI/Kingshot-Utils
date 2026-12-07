using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Schedule;

public enum MappingMatchKind
{
    Exact,
    Contains,
    Regex,
}

/// <summary>
/// One row of the API-event mapping: a name from the game's calendar (and optionally its category) stands for one of the owner's event
/// types. Mappings are tried in <see cref="SortOrder"/>; the first enabled match wins.
/// </summary>
public sealed record ScheduleMapping(
    long Id,
    MappingMatchKind MatchKind,
    string Pattern,
    string? Category,
    long EventTypeId,
    bool CreateEvent,
    bool CreateHunt,
    int? LeadMinutes,
    bool Enabled,
    int SortOrder
);

/// <summary>An API event name that matched no mapping.</summary>
public sealed record UnmappedEvent(string NameKey, int Kid, DateTime FirstSeenUtc, DateTime LastSeenUtc, int SeenCount);

/// <summary>What the owner still has to decide about the game's calendar. Read by the owner hint (S7) and the "needs you" list (S8).</summary>
public interface IScheduleMappingQueue
{
    /// <summary>Names not dismissed and seen within <c>schedule.unmapped_window_days</c> that no enabled mapping matches.</summary>
    Task<int> CountUnmappedAsync(CancellationToken ct);

    Task<Paged<UnmappedEvent>> ListUnmappedAsync(PageRequest page, CancellationToken ct);
}

/// <summary>
/// Matching of a mapping against an API event. Names are compared as <see cref="ScheduleKeys.NormalizeName"/> makes them (trimmed,
/// lower-cased, spaces collapsed), so "Bear  Hunt" and "bear hunt" are one name. A regex runs on that normalized name, case-insensitive.
/// </summary>
public static class MappingMatcher
{
    public const int MaxPattern = 200;
    public const int MaxCategory = 80;

    // A guard against a pattern that backtracks for ever, not a rule: a pattern that runs out of time simply does not match.
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    public static bool Matches(ScheduleMapping m, string nameKey, string? category)
    {
        if (!m.Enabled)
            return false;
        if (!string.IsNullOrWhiteSpace(m.Category) && !string.Equals(m.Category.Trim(), category?.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        switch (m.MatchKind)
        {
            case MappingMatchKind.Exact:
                return string.Equals(ScheduleKeys.NormalizeName(m.Pattern), nameKey, StringComparison.Ordinal);
            case MappingMatchKind.Contains:
                var part = ScheduleKeys.NormalizeName(m.Pattern);
                return part.Length > 0 && nameKey.Contains(part, StringComparison.Ordinal);
            default:
                try
                {
                    return Regex.IsMatch(nameKey, m.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                }
                catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
                {
                    return false;
                }
        }
    }

    /// <summary>The first mapping, in the order given, that matches; null when none does.</summary>
    public static ScheduleMapping? First(IEnumerable<ScheduleMapping> ordered, string nameKey, string? category) =>
        ordered.FirstOrDefault(m => Matches(m, nameKey, category));

    /// <summary>An error code (<c>Admin.ScheduleMapping.Error.{code}</c>) for a pattern that cannot be saved, or null.</summary>
    public static string? ValidatePattern(MappingMatchKind kind, string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Trim().Length > MaxPattern)
            return "Pattern";
        if (kind == MappingMatchKind.Regex)
        {
            try
            {
                _ = Regex.IsMatch("", pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            }
            catch (ArgumentException)
            {
                return "Regex";
            }
        }
        else if (ScheduleKeys.NormalizeName(pattern).Length == 0)
            return "Pattern";

        return null;
    }
}

/// <summary>The times of an event the mapping creates or moves, in one place.</summary>
public static class MappedEventTimes
{
    /// <summary>The sign-up deadline and the end: from the type, or the game's end when <paramref name="apiTimeWins"/> and it is after the start.</summary>
    public static (DateTime Deadline, DateTime Ends) Of(EventType type, DateTime startUtc, DateTime? apiEndUtc, bool apiTimeWins) =>
        (
            startUtc.AddMinutes(-Math.Max(0, type.DeadlineMinutes)),
            apiTimeWins && apiEndUtc is { } end && end > startUtc ? end : startUtc.AddMinutes(Math.Max(1, type.DurationMinutes))
        );
}

/// <summary>
/// Pairs the starts the game lists now with the events an earlier run made for the same name, so a start the game moved moves the event
/// instead of making a second one. An exact start always wins; the rest take the nearest unclaimed event within the window (the earlier
/// one on a tie). Each event is claimed once.
/// </summary>
public static class OccurrencePairing
{
    public static IReadOnlyList<long?> Pair(IReadOnlyList<DateTime> apiStarts, IReadOnlyList<(long Id, DateTime StartsUtc)> events, TimeSpan window)
    {
        var result = new long?[apiStarts.Count];
        var taken = new HashSet<long>();
        for (var i = 0; i < apiStarts.Count; i++)
        {
            foreach (var e in events)
            {
                if (e.StartsUtc == apiStarts[i] && taken.Add(e.Id))
                {
                    result[i] = e.Id;
                    break;
                }
            }
        }

        for (var i = 0; i < apiStarts.Count; i++)
        {
            if (result[i] is not null)
                continue;
            long? best = null;
            var bestGap = TimeSpan.MaxValue;
            DateTime bestStart = default;
            foreach (var e in events)
            {
                if (taken.Contains(e.Id))
                    continue;
                var gap = (e.StartsUtc - apiStarts[i]).Duration();
                if (gap > window)
                    continue;
                if (gap < bestGap || (gap == bestGap && e.StartsUtc < bestStart))
                {
                    best = e.Id;
                    bestGap = gap;
                    bestStart = e.StartsUtc;
                }
            }

            if (best is { } id)
            {
                taken.Add(id);
                result[i] = id;
            }
        }

        return result;
    }
}
