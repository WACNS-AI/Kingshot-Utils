using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// What the Templates page shows next to a text box: the text a type would send in one language, filled with sample values, from the
/// owner's override (saved or just typed) or the resource text. It uses the renderer's own text and placeholder rules, so the preview
/// and the real message cannot disagree.
/// </summary>
public static partial class NotifyTemplatePreview
{
    public const int MaxTitle = 120;
    public const int MaxBody = 300;

    [GeneratedRegex(@"\{(\w+)\}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Placeholder();

    /// <summary>Values for every placeholder any type uses.</summary>
    public static IReadOnlyDictionary<string, string> Sample { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = "Swordland Showdown",
            ["code"] = "KS2027",
            ["item"] = "KS2027",
            ["n"] = "30",
            ["when"] = "Mon 8 Dec, 18:00",
            ["team"] = "2",
            ["row"] = "3",
            ["rank"] = "7",
            ["inbox_note"] = "Please send a clearer screenshot",
            ["count"] = "3",
            ["items"] = "KS2027, KS2028, KS2029",
            ["more"] = "",
            ["day"] = "4",
            ["text"] = "Power fell 12%",
            ["title"] = "Dark mode is here",
            ["position"] = "2",
            ["site"] = "Kingshot Utils",
        };

    /// <summary>The names in <paramref name="text"/> that no message ever fills (they would be left out), in order of first use.</summary>
    public static IReadOnlyList<string> UnknownPlaceholders(string? text) =>
        string.IsNullOrEmpty(text)
            ? []
            : Placeholder().Matches(text).Select(m => m.Groups[1].Value).Where(n => !Sample.ContainsKey(n)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Title and body for a language. An empty override means the resource text; a type that merges uses its merged body when <paramref name="merged"/>.</summary>
    public static (string Title, string Body) Render(NotificationType type, string language, string? titleOverride, string? bodyOverride, bool merged = false)
    {
        var culture = Culture(language);
        var title = !string.IsNullOrWhiteSpace(titleOverride) ? titleOverride : NotificationRenderer.Text(type.TitleKey, culture);
        var body = merged && type.ManyBodyKey is { } many ? NotificationRenderer.Text(many, culture)
            : !string.IsNullOrWhiteSpace(bodyOverride) ? bodyOverride
            : NotificationRenderer.Text(type.BodyKey, culture);
        return (NotificationRenderer.Fill(title, Sample), NotificationRenderer.Fill(body, Sample));
    }

    /// <summary>The resource text of the type in a language, as the starting point shown under an empty box.</summary>
    public static (string Title, string Body) Default(NotificationType type, string language)
    {
        var culture = Culture(language);
        return (NotificationRenderer.Text(type.TitleKey, culture), NotificationRenderer.Text(type.BodyKey, culture));
    }

    /// <summary>Why a text cannot be saved, or null when it can.</summary>
    public static string? Problem(string? title, string? body) =>
        (title?.Trim().Length ?? 0) > MaxTitle ? "title" : (body?.Trim().Length ?? 0) > MaxBody ? "body" : null;

    /// <summary>
    /// True when some language has an override and an offered language has none: the people reading the empty one still get the resource
    /// text, which can differ in tone or wording from the owner's.
    /// </summary>
    public static bool HasGap(IReadOnlyCollection<(string Title, string Body)> perLanguage) =>
        perLanguage.Any(l => Filled(l)) && perLanguage.Any(l => !Filled(l));

    private static bool Filled((string Title, string Body) l) => !string.IsNullOrWhiteSpace(l.Title) || !string.IsNullOrWhiteSpace(l.Body);

    private static CultureInfo Culture(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("en");
        }
    }
}

/// <summary>The send log as a CSV file: the columns of the page, nothing else (no text, arguments or error messages).</summary>
public static class NotifyLogCsv
{
    public static readonly IReadOnlyList<string> Header = ["time_utc", "type", "channel", "recipient", "status", "reason", "attempts"];

    public static string Build(IEnumerable<LogRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', Header).Append("\r\n");
        foreach (var r in rows)
        {
            string[] cells =
            [
                r.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                r.TypeKey,
                r.Channel,
                r.Recipient,
                r.Status,
                r.SkipReason ?? "",
                r.Attempts.ToString(CultureInfo.InvariantCulture),
            ];
            sb.AppendJoin(',', cells.Select(Cell)).Append("\r\n");
        }

        return sb.ToString();
    }

    /// <summary>A cell that cannot run as a spreadsheet formula and is quoted when it holds a separator.</summary>
    public static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
