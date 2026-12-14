namespace Kingshot_Utils.Features.Theming;

public static class V2Fonts
{
    // The fonts a v2 page preloads: Inter always, Noto Sans Arabic as well on right-to-left pages. At most two, so the preloads
    // do not compete with the page's own critical requests. Plain paths: the layout adds the ?v= hash (asp-append-version),
    // which is the same hash 01-fonts.css carries, so the preload is the file the stylesheet then reuses.
    public static IReadOnlyList<string> Preloads(bool rtl) => Preloads(rtl, false);

    /// <summary>With <paramref name="cutFonts"/> (low-data mode) nothing is preloaded: the page falls back to the device's own fonts.</summary>
    public static IReadOnlyList<string> Preloads(bool rtl, bool cutFonts) =>
        cutFonts
            ? []
            : rtl
            ? ["/fonts/Inter-Variable.woff2", "/fonts/NotoSansArabic-Variable.woff2"]
            : ["/fonts/Inter-Variable.woff2"];
}
