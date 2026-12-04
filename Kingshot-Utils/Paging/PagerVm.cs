using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Paging;

/// <summary>
/// What the shared <c>_Pager</c> partial needs: where we are, how many pages there are, and the page-number window.
/// <see cref="Size"/> is optional; with it the pager can say "Rows 26–50 of 312", without it "Page 2 of 13".
/// </summary>
public sealed record PagerVm(int Page, int Pages, long Total, string Param = "page", int Size = 0)
{
    public const int WindowSize = 5;

    /// <summary>
    /// Keyset mode: the pager shows Newest, Newer and Older links built from cursors, with no page numbers. Set by
    /// <see cref="ForKeyset{T}"/>; null in the page-number mode.
    /// </summary>
    public KeysetNav? Keyset { get; init; }

    public static PagerVm ForKeyset<T>(KeysetPage<T> page, string? fragment = null) =>
        new(1, 1, 0) { Keyset = new KeysetNav(page.NewerCursor, page.OlderCursor, fragment, page.Restart) };

    public static PagerVm For<T>(Paged<T> paged, string param = "page") => new(paged.Page, paged.Pages, paged.Total, param, paged.Size);

    public bool Visible => Keyset is { } k ? k.HasNewer || k.HasOlder || k.Restart : Pages > 1;

    /// <summary>1-based first row on this page, or 0 without a size.</summary>
    public int FirstRow => Size > 0 ? (Page - 1) * Size + 1 : 0;

    /// <summary>1-based last row on this page, or 0 without a size.</summary>
    public int LastRow => Size > 0 ? (int)Math.Min(Total, (long)Page * Size) : 0;

    /// <summary>Up to <see cref="WindowSize"/> consecutive page numbers around <see cref="Page"/>, kept inside 1…Pages.</summary>
    public IReadOnlyList<int> Window
    {
        get
        {
            var pages = Math.Max(1, Pages);
            var count = Math.Min(WindowSize, pages);
            var start = Math.Clamp(Page - WindowSize / 2, 1, pages - count + 1);
            return Enumerable.Range(start, count).ToArray();
        }
    }

    /// <summary>True when the window starts after page 1, so a "1" link and a gap go before it.</summary>
    public bool ShowFirst => Window[0] > 1;

    /// <summary>True when the window ends before the last page, so a gap and a last-page link go after it.</summary>
    public bool ShowLast => Window[^1] < Pages;

    /// <summary>
    /// The URL for <paramref name="page"/>: every query parameter except <paramref name="param"/> is kept, then the
    /// parameter is appended. Page 1 (or less) drops the parameter so the first page has the clean URL.
    /// </summary>
    public static string Href(string path, IQueryCollection query, string param, int page)
    {
        var parts = new List<string>();
        foreach (var (key, values) in query)
        {
            if (string.Equals(key, param, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var value in values)
                parts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value ?? string.Empty)}");
        }

        if (page > 1)
            parts.Add($"{Uri.EscapeDataString(param)}={page}");

        return parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
    }

    /// <summary>
    /// The one-shot keys an action's redirect leaves on the URL (the "done" notice, its counts, an error code). They
    /// describe the save that just happened, so a pager link must not carry them: the notice would show again on every page.
    /// </summary>
    private static readonly string[] FlashKeys = ["done", "saved", "error", "n", "k", "x"];

    /// <summary>
    /// The URL for a keyset move: every query parameter except the cursor ones (the old <c>page</c> too) and the one-shot
    /// flash keys is kept, so filters travel with the cursor. A null cursor gives the first page.
    /// </summary>
    public static string KeysetHref(string path, IQueryCollection query, string? cursorParam, string? cursor, string? fragment = null)
    {
        var parts = new List<string>();
        foreach (var (key, values) in query)
        {
            if (
                string.Equals(key, KeysetCursor.BeforeParam, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, KeysetCursor.AfterParam, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "page", StringComparison.OrdinalIgnoreCase)
                || FlashKeys.Contains(key, StringComparer.OrdinalIgnoreCase)
            )
                continue;
            foreach (var value in values)
                parts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value ?? string.Empty)}");
        }

        if (cursorParam is not null && cursor is not null)
            parts.Add($"{cursorParam}={Uri.EscapeDataString(cursor)}");

        var url = parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
        return fragment is null ? url : url + "#" + fragment;
    }
}

/// <summary>The cursors a keyset pager links to; each is null at that end of the list.</summary>
public sealed record KeysetNav(string? NewerCursor, string? OlderCursor, string? Fragment = null, bool Restart = false)
{
    public bool HasNewer => NewerCursor is not null;

    public bool HasOlder => OlderCursor is not null;
}
