using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Kingshot_Utils.Localization;

/// <summary>Times in views: UTC ISO-8601 in <c>datetime</c>, rewritten to the viewer's local time by site.js.</summary>
public static class TimeHtmlExtensions
{
    /// <summary>
    /// <c>&lt;time data-local="both|date|time" datetime="2026-10-26T07:33:20Z"&gt;</c>. The text is the UTC time, which
    /// shows when scripts are off. A null or empty value renders the localized "not available".
    /// </summary>
    public static IHtmlContent LocalTime(this IHtmlHelper html, string? iso, string mode = "both")
    {
        if (string.IsNullOrEmpty(iso))
            return html.NotAvailable();

        var tag = new TagBuilder("time");
        tag.Attributes["data-local"] = mode;
        tag.Attributes["datetime"] = iso;
        tag.InnerHtml.Append(Fallback(iso));
        return tag;
    }

    /// <summary>"2026-10-26 07:33 UTC" from an ISO string.</summary>
    internal static string Fallback(string iso) => (iso.Length >= 16 ? iso[..16].Replace('T', ' ') : iso) + " UTC";
}
