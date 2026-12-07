using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Localization.Audit;

/// <summary>
/// Reads the site's resource tables and compares a language with the default one. Pure of the web: tests feed it plain dictionaries.
/// Problems: a key that is <c>missing</c> or <c>blank</c>, a <c>placeholder-mismatch</c> ({0} and {1} must be the same set), a
/// plural family that lacks one of the five suffixes (<c>plural-incomplete</c>), and text equal to the default (<c>same-as-default</c>,
/// information only).
/// </summary>
public static partial class ResxAuditor
{
    public const string SourceKey = "resx";

    private static readonly ResourceManager Manager = new("Kingshot_Utils.Resources.SharedResource", typeof(SharedResource).Assembly);

    /// <summary>
    /// The texts of a culture's own resource file, or null when the site has no file for it. A regional culture (ar-SA) uses its language's
    /// file. English is the neutral file, so any English culture reads it.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? ReadCulture(CultureInfo culture)
    {
        for (var c = culture; !Equals(c, CultureInfo.InvariantCulture); c = c.Parent)
        {
            var set = TryGet(c);
            if (set is not null)
                return Strings(set);
        }

        return culture.TwoLetterISOLanguageName == "en" ? Strings(TryGet(CultureInfo.InvariantCulture)!) : null;
    }

    private static ResourceSet? TryGet(CultureInfo culture)
    {
        try
        {
            return Manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        }
        catch (Exception ex) when (ex is MissingManifestResourceException or MissingSatelliteAssemblyException or FileNotFoundException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> Strings(ResourceSet set)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry e in set)
        {
            if (e is { Key: string key, Value: string value })
                map[key] = value;
        }

        return map;
    }

    [GeneratedRegex(@"\{(\d+)")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"^(?<base>.+)\.(?<cat>One|Two|Few|Many|Other)$")]
    private static partial Regex PluralKeyRegex();

    /// <summary>The set of <c>{n}</c> indexes in a text.</summary>
    public static IReadOnlySet<string> Placeholders(string text) => PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether a plural key (Data.UpdatedMinutes.Two) belongs to a family: its base name and category, or null.</summary>
    public static (string Base, string Category)? PluralPart(string key) =>
        PluralKeyRegex().Match(key) is { Success: true } m ? (m.Groups["base"].Value, m.Groups["cat"].Value) : null;

    /// <summary>
    /// Compares <paramref name="culture"/> (name <paramref name="cultureName"/>) with <paramref name="reference"/>. A null <paramref name="target"/>
    /// (no file) makes every key missing. <paramref name="sameAsDefaultOk"/> lists key prefixes allowed to equal the default text.
    /// </summary>
    public static IReadOnlyList<MissingText> Compare(
        string cultureName,
        IReadOnlyDictionary<string, string> reference,
        IReadOnlyDictionary<string, string>? target,
        IReadOnlyList<string> sameAsDefaultOk
    )
    {
        var found = new List<MissingText>();
        foreach (var (key, defaultText) in reference)
        {
            if (target is null || !target.TryGetValue(key, out var text))
            {
                found.Add(new MissingText(SourceKey, key, cultureName, AuditProblems.Missing, null, defaultText));
                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (!string.IsNullOrWhiteSpace(defaultText))
                    found.Add(new MissingText(SourceKey, key, cultureName, AuditProblems.Blank, null, defaultText));
                continue;
            }

            if (PlaceholdersDiffer(key, defaultText, text))
                found.Add(new MissingText(SourceKey, key, cultureName, AuditProblems.PlaceholderMismatch, null, defaultText));
            else if (text == defaultText && defaultText.Any(char.IsLetter) && !sameAsDefaultOk.Any(p => key.StartsWith(p, StringComparison.Ordinal)))
                found.Add(new MissingText(SourceKey, key, cultureName, AuditProblems.SameAsDefault, null, defaultText));
        }

        if (target is not null)
        {
            foreach (var family in target.Keys.Concat(reference.Keys).Select(PluralPart).Where(p => p is not null).Select(p => p!.Value.Base).Distinct(StringComparer.Ordinal))
            {
                if (Plural.Suffixes.Any(s => !target.ContainsKey(family + "." + s)))
                    found.Add(new MissingText(SourceKey, family, cultureName, AuditProblems.PluralIncomplete, null, reference.GetValueOrDefault(family + ".Other")));
            }
        }

        return found;
    }

    /// <summary>
    /// Whether the placeholders differ. A singular or dual plural form may leave the number out ("دقيقتان"), so for the
    /// One and Two keys a subset is fine; anything the default lacks, or a missing one elsewhere, is a mismatch.
    /// </summary>
    internal static bool PlaceholdersDiffer(string key, string defaultText, string text)
    {
        var want = Placeholders(defaultText);
        var have = Placeholders(text);
        if (want.SetEquals(have))
            return false;
        return !(PluralPart(key) is { Category: "One" or "Two" } && have.IsSubsetOf(want));
    }
}
