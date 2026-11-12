using System.Globalization;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Game numbers in views. Null always renders the localized "not available" (never 0). Numbers use the
/// current culture's grouping with Latin digits.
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

    /// <summary>Exact value, e.g. 1,032,701,402.</summary>
    public static IHtmlContent Number(this IHtmlHelper html, long? value) =>
        value is { } v ? Data(v, Exact(v), title: null) : NotAvailable(html);

    /// <summary>
    /// Short form for scanning (1.03B, 948M); the exact value stays in the element's title and value attribute.
    /// Values under 10,000 are shown exactly.
    /// </summary>
    public static IHtmlContent CompactNumber(this IHtmlHelper html, long? value)
    {
        if (value is not { } v) return NotAvailable(html);
        var compact = Compact(html, v);
        return compact is null ? Data(v, Exact(v), title: null) : Data(v, compact, Exact(v));
    }

    /// <summary>A kingdom rank as "#4", or not available.</summary>
    public static IHtmlContent Rank(this IHtmlHelper html, int? rank) =>
        rank is { } r and > 0 ? Data(r, "#" + r.ToString(CultureInfo.InvariantCulture), title: null) : NotAvailable(html);

    /// <summary>Any small integer stat (levels, VIP), or not available.</summary>
    public static IHtmlContent Number(this IHtmlHelper html, int? value) => html.Number((long?)value);

    public static IHtmlContent NotAvailable(this IHtmlHelper html)
    {
        var span = new TagBuilder("span");
        span.AddCssClass("na");
        span.InnerHtml.Append(Localizer(html)["NotAvailable"].Value);
        return span;
    }

    public static string Exact(long value) => value.ToString("N0", NumberCulture());

    private static string? Compact(IHtmlHelper html, long value)
    {
        var abs = Math.Abs((double)value);
        if (abs < 10_000) return null;

        for (var i = 0; i < Scales.Length; i++)
        {
            var (divisor, key) = Scales[i];
            if (abs < divisor) continue;

            var scaled = abs / divisor;
            var format = scaled < 10 ? "0.##" : scaled < 100 ? "0.#" : "0";
            var text = Math.Round(scaled, scaled < 10 ? 2 : scaled < 100 ? 1 : 0, MidpointRounding.AwayFromZero);
            if (text >= 1000 && i > 0)
            {
                // 999.95M rounds to 1000M: show it as 1B instead.
                (divisor, key) = Scales[i - 1];
                text = Math.Round(abs / divisor, 2, MidpointRounding.AwayFromZero);
                format = "0.##";
            }

            var number = (value < 0 ? "-" : "") + text.ToString(format, NumberCulture());
            return Localizer(html)[key, number].Value;
        }

        return null;
    }

    private static IHtmlContent Data(long value, string text, string? title)
    {
        var tag = new TagBuilder("data");
        tag.AddCssClass("num");
        tag.Attributes["value"] = value.ToString(CultureInfo.InvariantCulture);
        if (title is not null) tag.Attributes["title"] = title;
        tag.InnerHtml.Append(text);
        return tag;
    }

    /// <summary>The current culture's separators, but always Latin digits (matches site.js).</summary>
    private static NumberFormatInfo NumberCulture() => CultureInfo.CurrentCulture.NumberFormat;

    private static IStringLocalizer Localizer(IHtmlHelper html) =>
        html.ViewContext.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
}
