using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Kingshot_Utils.Localization;

/// <summary>How numbers print in one language: digit set, decimal and group separator, minus sign.</summary>
public sealed record NumberStyle(string Digits, string Decimal, string Group, string Negative)
{
    public const string Latin = "latin";
    public const string Native = "native";

    public static NumberStyle Default { get; } = new(Latin, ".", ",", "-");
}

/// <summary>
/// The number style per language (setting <c>i18n.number_styles</c>), applied once per request by cloning the request culture
/// (<see cref="NumberStyleMiddleware"/>), so every <c>ToString("N0")</c> and <c>"P0"</c> prints the same way as the display helpers.
/// Q1 ships Latin digits only: <c>native</c> is accepted in the JSON shape but rejected on save, because only the display helpers
/// could honour it and a page would mix digit shapes.
/// </summary>
public static class LanguageNumberStyles
{
    public const string ErrNativeLater = "Setting.i18n.number_styles.Native";
    public const string ErrShape = "Setting.i18n.number_styles.Shape";

    private static readonly System.Text.RegularExpressions.Regex CultureCode = new("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, NumberStyle>> Parsed = new();
    private static readonly ConcurrentDictionary<string, CultureInfo> Clones = new();

    /// <summary>The set the helpers use outside a request (a job, a test); the middleware keeps it current.</summary>
    private static volatile IReadOnlyDictionary<string, NumberStyle> _active = Parse(
        JsonDocument.Parse("""{"ar":{"digits":"latin","decimal":".","group":",","negative":"-"}}""").RootElement
    );

    public static IReadOnlyDictionary<string, NumberStyle> Active => _active;

    /// <summary>The styles of a setting value, by two-letter language or full culture name. Entries that do not read are left out.</summary>
    public static IReadOnlyDictionary<string, NumberStyle> Parse(JsonElement value)
    {
        var raw = value.GetRawText();
        if (Parsed.Count > 32)
            Parsed.Clear();
        return Parsed.GetOrAdd(
            raw,
            _ =>
            {
                var map = new Dictionary<string, NumberStyle>(StringComparer.OrdinalIgnoreCase);
                if (value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in value.EnumerateObject())
                    {
                        if (ReadStyle(p.Value) is { } style)
                            map[p.Name] = style;
                    }
                }

                return map;
            }
        );
    }

    private static NumberStyle? ReadStyle(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        string? Get(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var digits = Get("digits") ?? NumberStyle.Latin;
        var dec = Get("decimal");
        var group = Get("group");
        var neg = Get("negative");
        if (string.IsNullOrEmpty(dec) || group is null || string.IsNullOrEmpty(neg))
            return null;
        return new NumberStyle(digits, dec, group, neg);
    }

    /// <summary>The save rule: an object of styles, each with a separator pair that differs, Latin digits only in Q1 (<c>native</c> is "later").</summary>
    public static string? Validate(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
            return ErrShape;
        foreach (var p in value.EnumerateObject())
        {
            if (ReadStyle(p.Value) is not { } style)
                return ErrShape;
            if (style.Digits == NumberStyle.Native)
                return ErrNativeLater;
            if (style.Digits != NumberStyle.Latin)
                return ErrShape;
            if (style.Decimal == style.Group || style.Decimal.Length > 2 || style.Group.Length > 2 || style.Negative.Length > 2)
                return ErrShape;
            if (!CultureCode.IsMatch(p.Name))
                return ErrShape;
        }

        return null;
    }

    /// <summary>Makes <paramref name="styles"/> the set used outside a request.</summary>
    public static void Use(IReadOnlyDictionary<string, NumberStyle> styles) => _active = styles;

    /// <summary>The style for a culture: the full name first ("ar-EG"), then the language ("ar"); null when the language has none (the .NET culture applies as it is).</summary>
    public static NumberStyle? StyleFor(CultureInfo culture, IReadOnlyDictionary<string, NumberStyle> styles) =>
        styles.TryGetValue(culture.Name, out var exact) ? exact
        : styles.TryGetValue(culture.TwoLetterISOLanguageName, out var lang) ? lang
        : null;

    /// <summary>
    /// A cached read-only clone of <paramref name="culture"/> with the language's style, or the culture itself when it has none.
    /// The clone also drives how forms parse decimals in that language (model binding uses <c>CurrentCulture</c>): inputs use the
    /// same separators the page shows.
    /// </summary>
    public static CultureInfo For(CultureInfo culture, IReadOnlyDictionary<string, NumberStyle> styles)
    {
        if (StyleFor(culture, styles) is not { } style)
            return culture;
        var key = $"{culture.Name}|{style.Digits}|{style.Decimal}|{style.Group}|{style.Negative}";
        if (Clones.Count > 64)
            Clones.Clear();
        return Clones.GetOrAdd(
            key,
            _ =>
            {
                var clone = (CultureInfo)culture.Clone();
                var f = clone.NumberFormat;
                f.NumberDecimalSeparator = f.CurrencyDecimalSeparator = f.PercentDecimalSeparator = style.Decimal;
                f.NumberGroupSeparator = f.CurrencyGroupSeparator = f.PercentGroupSeparator = style.Group;
                f.NegativeSign = style.Negative;
                return CultureInfo.ReadOnly(clone);
            }
        );
    }

    /// <summary>Whether <paramref name="culture"/> is one of the clones made here.</summary>
    public static bool IsStyled(CultureInfo culture) => Clones.Values.Any(c => ReferenceEquals(c, culture));

    /// <summary>The number format the display helpers print with: the current culture's (already styled in a request), styled with the active set otherwise.</summary>
    public static NumberFormatInfo Format()
    {
        var culture = CultureInfo.CurrentCulture;
        return (IsStyled(culture) ? culture : For(culture, _active)).NumberFormat;
    }
}
