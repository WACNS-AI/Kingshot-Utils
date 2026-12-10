using System.Globalization;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Players;

namespace Kingshot_Utils.Features.Intel.Profile;

/// <summary>A hero of the lineup with its place in the full hero list (the "All heroes" fold and the <c>?hero=</c> link use that place).</summary>
public sealed record LineupEntry(HeroVm Hero, int Index);

/// <summary>Gear slots at or above the finished level. <see cref="Known"/> is false when no slot has a level at all (shown as "Not available", never 0 of 4).</summary>
public sealed record GearCompletion(int Complete, int Slots, bool Known);

/// <summary>Former names for the "Also known as" line: the shown ones (newest first) and how many more there are.</summary>
public sealed record AkaNames(IReadOnlyList<NameChange> Shown, int More);

/// <summary>Pure rules of the profile page. Every number arrives as an argument (from <see cref="ProfileOptions"/>); nothing here is a setting of its own.</summary>
public static class ProfileMath
{
    /// <summary>The hero's gear slots at or above <paramref name="fullEnhancement"/>, out of <paramref name="slotsPerHero"/>.</summary>
    public static GearCompletion Completion(IReadOnlyList<HeroGearVm> gear, int fullEnhancement, int slotsPerHero)
    {
        var slots = Math.Max(1, slotsPerHero);
        var known = gear.Any(g => g.EnhancementLevel is not null);
        var complete = gear.Count(g => g.EnhancementLevel is { } level && level >= fullEnhancement);
        return new GearCompletion(Math.Min(complete, slots), slots, known);
    }

    /// <summary>The strongest <paramref name="count"/> heroes by power. A hero with no power sorts last; ties keep the API's order.</summary>
    public static IReadOnlyList<LineupEntry> Lineup(IReadOnlyList<HeroVm> heroes, int count) =>
        heroes
            .Select((hero, index) => new LineupEntry(hero, index))
            .OrderBy(e => e.Hero.Power is null ? 1 : 0)
            .ThenByDescending(e => e.Hero.Power ?? 0)
            .ThenBy(e => e.Index)
            .Take(Math.Max(0, count))
            .ToList();

    /// <summary>
    /// At most <paramref name="max"/> chips are drawn in all: when there are more, the first <c>max - 1</c> stay and the rest fold into one "+n" chip
    /// (the caller draws it). Order is kept.
    /// </summary>
    public static (IReadOnlyList<T> Shown, IReadOnlyList<T> Folded) FoldChips<T>(IReadOnlyList<T> chips, int max)
    {
        var limit = Math.Max(1, max);
        if (chips.Count <= limit)
            return (chips, []);
        var keep = limit - 1;
        return (chips.Take(keep).ToList(), chips.Skip(keep).ToList());
    }

    /// <summary>The language chip: the native name when the code is a .NET culture name or two-letter code, else the raw code upper-cased. Null for no code.</summary>
    public static string? LanguageLabel(string? raw)
    {
        var code = raw?.Trim();
        if (string.IsNullOrEmpty(code))
            return null;
        if (code.Length <= 8 && code.All(c => char.IsAsciiLetter(c) || c == '-' || c == '_'))
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(code.Replace('_', '-'));
                var native = culture.NativeName;
                if (
                    culture.Name.Length > 0
                    && (culture.CultureTypes & CultureTypes.UserCustomCulture) == 0
                    && !string.IsNullOrWhiteSpace(native)
                    && !native.StartsWith("Invariant", StringComparison.OrdinalIgnoreCase)
                )
                    return char.ToUpper(native[0], culture) + native[1..];
            }
            catch (CultureNotFoundException)
            {
                // Not a culture: fall through to the raw code.
            }
        }

        return code.ToUpperInvariant();
    }

    /// <summary>
    /// The former names, newest first, each with the day it was left. A name equal to the current one is not "former". At most
    /// <paramref name="max"/> are shown (0 hides the line); the rest are counted.
    /// </summary>
    public static AkaNames Aka(IReadOnlyList<NameChange> renames, string? currentName, int max)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(currentName))
            seen.Add(currentName);
        var former = new List<NameChange>();
        foreach (var change in renames.OrderByDescending(r => r.Day))
        {
            if (seen.Add(change.From))
                former.Add(change);
        }

        if (max <= 0)
            return new AkaNames([], 0);
        return new AkaNames(former.Take(max).ToList(), Math.Max(0, former.Count - max));
    }
}
