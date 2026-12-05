namespace Kingshot_Utils.Components;

/// <summary>
/// The two page widths (DESIGN.md, Layout). A reading page sets <c>ViewData[PageWidth.Key] = PageWidth.Reading</c> and sits in
/// the 48rem column; every other page is a data page at the content maximum.
/// </summary>
public static class PageWidth
{
    public const string Key = "PageWidth";
    public const string Reading = "reading";
}
