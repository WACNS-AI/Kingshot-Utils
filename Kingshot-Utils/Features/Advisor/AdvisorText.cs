using System.Globalization;
using System.Resources;
using Kingshot_Utils.Localization;

namespace Kingshot_Utils.Features.Advisor;

/// <summary>
/// The advisor's sentences in the reader's language. The plan is worked out in plain code with no request at hand, so it reads
/// the site's string table (Resources/SharedResource*.resx) for the current UI culture directly. English is the table's neutral
/// language: a test or a caller with no culture set reads the same English the plan always wrote. Numbers use the site's display
/// format (Latin digits in Arabic); times use the language's own pattern from the table and stay left to right in Arabic text.
/// </summary>
public static class AdvisorText
{
    private static readonly ResourceManager Strings = new("Kingshot_Utils.Resources.SharedResource", typeof(AdvisorText).Assembly);

    /// <summary>The text for <paramref name="key"/>; a missing key shows itself, so a gap is seen, not hidden.</summary>
    public static string Get(string key) => Strings.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>The text for <paramref name="key"/> with its placeholders filled (numbers in the display format).</summary>
    public static string Format(string key, params object?[] args) => string.Format(NumberHtmlExtensions.DisplayFormat(), Get(key), args);

    /// <summary>A UTC time as the plan writes it ("Nov 27, 12:00 UTC" in English), the zone kept with the time it names.</summary>
    public static string When(DateTimeOffset at) =>
        Ltr(at.UtcDateTime.ToString(Get("Advisor.TimeFormat"), CultureInfo.InvariantCulture) + " UTC");

    /// <summary>A date and time to the minute ("2026-11-27 12:00 UTC"), the format the event lines use in every language.</summary>
    public static string Stamp(DateTimeOffset at) => Ltr(at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC");

    /// <summary>A building and its level ("Range 25").</summary>
    internal static string Level(string building, int level) => Format("Advisor.Level", building, level);

    /// <summary>Joins names the way the language lists them ("Embassy, Range").</summary>
    internal static string List(IEnumerable<string> items) => string.Join(Get("Advisor.ListSeparator"), items);

    /// <summary>
    /// Keeps a time left to right inside a right-to-left sentence (isolated, so its digits and separators are not reordered);
    /// a left-to-right language gets the text unchanged.
    /// </summary>
    private static string Ltr(string text) => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "⁦" + text + "⁩" : text;
}
