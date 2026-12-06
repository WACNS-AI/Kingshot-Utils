using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Game numbers in views. Null always renders the localized "not available" (never 0); in table cells pass
/// <c>nullMark: true</c> to show a short dash that still reads "not available" to screen readers. Numbers use
/// Latin digits; Arabic uses "." for decimals and "," for grouping so the two can never be confused.
/// </summary>
public static class NumberHtmlExtensions
{
    private static readonly (double Divisor, string Key)[] Scales =
    [
        (1e12, "Num.Trillion"),
        (1e9, "Num.Billion"),
        (1e6, "Num.Million"),
        (1e3, "Num.Thousand"),
    ];

    private static readonly ConcurrentDictionary<string, NumberFormatInfo> ArabicFormats = new();

    /// <summary>Exact value, e.g. 1,032,701,402.</summary>
    public static IHtmlContent Number(this IHtmlHelper html, long? value, bool nullMark = false) =>
        value is { } v ? Data(v, Exact(v), title: null) : NotAvailable(html, nullMark);

    /// <summary>
    /// Short form for scanning (1.03B, 948M); the exact value stays in the element's title and value attribute.
    /// Values under 10,000 are shown exactly.
    /// </summary>
    public static IHtmlContent CompactNumber(this IHtmlHelper html, long? value, bool nullMark = false)
    {
        if (value is not { } v)
            return NotAvailable(html, nullMark);
        var l = Localizer(html);
        var compact = CompactText(v, (key, number) => l[key, number].Value);
        return compact is null ? Data(v, Exact(v), title: null) : Data(v, compact, Exact(v));
    }

    /// <summary>The same short form as plain text ("1.03B"), for attributes such as a link preview.</summary>
    public static string CompactPlain(this IHtmlHelper html, long value)
    {
        var l = Localizer(html);
        return CompactText(value, (key, number) => l[key, number].Value) ?? Exact(value);
    }

    /// <summary>A kingdom rank as "#4", or not available.</summary>
    public static IHtmlContent Rank(this IHtmlHelper html, int? rank, bool nullMark = false) =>
        rank is { } r and > 0 ? Data(r, "#" + r.ToString(CultureInfo.InvariantCulture), title: null) : NotAvailable(html, nullMark);

    /// <summary>Any small integer stat (levels, VIP), or not available.</summary>
    public static IHtmlContent Number(this IHtmlHelper html, int? value, bool nullMark = false) => html.Number((long?)value, nullMark);

    /// <summary>
    /// The localized "not available". With <paramref name="mark"/>, a dash keeps narrow table columns narrow and
    /// the words stay for screen readers.
    /// </summary>
    public static IHtmlContent NotAvailable(this IHtmlHelper html, bool mark = false)
    {
        var text = Localizer(html)["NotAvailable"].Value;
        var span = new TagBuilder("span");
        span.AddCssClass("na");
        if (!mark)
        {
            span.InnerHtml.Append(text);
            return span;
        }

        span.AddCssClass("na--mark");
        span.Attributes["title"] = text;
        var dash = new TagBuilder("span");
        dash.Attributes["aria-hidden"] = "true";
        dash.InnerHtml.Append("—");
        var words = new TagBuilder("span");
        words.AddCssClass("k-sr");
        words.InnerHtml.Append(text);
        span.InnerHtml.AppendHtml(dash);
        span.InnerHtml.AppendHtml(words);
        return span;
    }

    public static string Exact(long value) => value.ToString("N0", DisplayFormat());

    /// <summary>
    /// The short form of <paramref name="value"/> ("1.03B"), or null under 10,000. <paramref name="scale"/> turns a
    /// scale key (Num.Billion) and the formatted number into the localized text.
    /// </summary>
    public static string? CompactText(long value, Func<string, string, string> scale)
    {
        var abs = Math.Abs((double)value);
        if (abs < 10_000)
            return null;

        for (var i = 0; i < Scales.Length; i++)
        {
            var (divisor, key) = Scales[i];
            if (abs < divisor)
                continue;

            var scaled = abs / divisor;
            var format =
                scaled < 10 ? "0.##"
                : scaled < 100 ? "0.#"
                : "0";
            var text = Math.Round(
                scaled,
                scaled < 10 ? 2
                    : scaled < 100 ? 1
                    : 0,
                MidpointRounding.AwayFromZero
            );
            if (text >= 1000 && i > 0)
            {
                // 999.95M rounds to 1000M: show it as 1B instead.
                (divisor, key) = Scales[i - 1];
                text = Math.Round(abs / divisor, 2, MidpointRounding.AwayFromZero);
                format = "0.##";
            }

            var number = (value < 0 ? "-" : "") + text.ToString(format, DisplayFormat());
            // Number and unit never part at a line break: a no-break space in every language.
            return scale(key, number).Replace(' ', ' ');
        }

        return null;
    }

    private static IHtmlContent Data(long value, string text, string? title)
    {
        var tag = new TagBuilder("data");
        tag.AddCssClass("num");
        tag.Attributes["value"] = value.ToString(CultureInfo.InvariantCulture);
        if (title is not null)
            tag.Attributes["title"] = title;
        tag.InnerHtml.Append(text);
        return tag;
    }

    /// <summary>
    /// The current culture's number format with Latin digits. Arabic gets the Latin-digit convention ("." decimal,
    /// "," grouping, plain minus) instead of the culture's own separators, which read like each other.
    /// </summary>
    public static NumberFormatInfo DisplayFormat()
    {
        var culture = CultureInfo.CurrentCulture;
        if (culture.TwoLetterISOLanguageName != "ar")
            return culture.NumberFormat;
        return ArabicFormats.GetOrAdd(
            culture.Name,
            _ =>
            {
                var f = (NumberFormatInfo)culture.NumberFormat.Clone();
                f.NumberDecimalSeparator = ".";
                f.NumberGroupSeparator = ",";
                f.PercentDecimalSeparator = ".";
                f.PercentGroupSeparator = ",";
                f.NegativeSign = "-";
                return NumberFormatInfo.ReadOnly(f);
            }
        );
    }

    private static IStringLocalizer Localizer(IHtmlHelper html) =>
        html.ViewContext.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
}
