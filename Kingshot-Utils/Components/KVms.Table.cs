using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Components;

/// <summary>One tab of <see cref="KTabsVm"/>: a link to a view of the same page. <see cref="Count"/> (optional) is shown beside the label.</summary>
public sealed record KTabVm(string Label, string Href, bool Active, int? Count = null);

/// <summary>
/// A row of in-page tabs (<c>K/_Tabs</c>). Each tab is a link, so the URL says which one is open and no script is needed;
/// the active one carries <c>aria-current="page"</c>. <see cref="Label"/> names the group for screen readers.
/// </summary>
public sealed record KTabsVm(string Label, IReadOnlyList<KTabVm> Items, bool Wrap = false);

/// <summary>
/// A bottom sheet on phones and a centred panel on wide screens (<c>K/_Sheet</c>), drawn by a native <c>dialog</c>.
/// <see cref="Id"/> is the dialog's id and what a trigger points at; <see cref="Body"/> is its content.
/// </summary>
public sealed record KSheetVm(string Id, string Title, IHtmlContent Body);

/// <summary>One legend entry of a chart: <see cref="Series"/> is 1 to 6, the <c>--k-series-n</c> colour it names.</summary>
public sealed record KChartKeyVm(string Label, int Series);

/// <summary>
/// The frame around a chart (<c>K/_ChartFrame</c>): a titled figure, an optional one-line <see cref="Summary"/> (what the chart
/// says, for people who cannot see it), the chart itself as <see cref="Body"/>, a <see cref="Legend"/>, and the same numbers as
/// a table in <see cref="DataTable"/>, offered under "View as table".
/// </summary>
public sealed record KChartFrameVm(
    string Id,
    string Title,
    IHtmlContent Body,
    string? Summary = null,
    IHtmlContent? DataTable = null,
    IReadOnlyList<KChartKeyVm>? Legend = null
);

/// <summary>
/// A collapsible panel (<c>K/_Fold</c>), a native <c>details</c>. <see cref="Open"/> is the page's decision (usually
/// <see cref="Folded"/>, which asks <see cref="ListFolds.IsOpen"/>). A heavy section that starts closed passes
/// <see cref="LoadKey"/>: instead of its rows the fold holds a link that reloads the page with <c>?open=LoadKey</c> (the rest of the
/// query is kept, the fold's id is the fragment), and the page treats <see cref="IsRequested"/> as "attention", so it opens.
/// <c>open</c> holds a comma list (<c>?open=signals,nodata</c>): opening a second fold keeps the first. <see cref="LoadHint"/>
/// replaces the generic "This list is long" line above the load link.
/// </summary>
public sealed record KFoldVm(
    string Id,
    string Title,
    bool Open,
    IHtmlContent Body,
    string? Hint = null,
    string? LoadKey = null,
    int? HeadingLevel = null,
    string? LoadHint = null
)
{
    public const string OpenParam = "open";

    /// <summary>A fold whose state follows the owner's "fold lists longer than N rows" setting (see <see cref="ListFolds"/>).</summary>
    public static KFoldVm Folded(
        string id,
        string title,
        long rows,
        int limit,
        IHtmlContent body,
        bool attention = false,
        string? hint = null,
        string? loadKey = null,
        int? headingLevel = null,
        string? loadHint = null
    ) => new(id, title, ListFolds.IsOpen(rows, limit, attention), body, hint, loadKey, headingLevel, loadHint);

    /// <summary>True when the query asks for <paramref name="key"/> to be open (<c>?open=key</c>, or <c>?open=other,key</c>).</summary>
    public static bool IsRequested(IQueryCollection query, string key) =>
        query.TryGetValue(OpenParam, out var values)
        && values.Any(v => v is not null && v.Split(',', StringSplitOptions.TrimEntries).Contains(key, StringComparer.Ordinal));

    /// <summary>
    /// The URL that reloads the page with <paramref name="key"/> open, next to any key already open (appended to the
    /// <c>open</c> comma list, no duplicates): every other query value is kept, the fragment is the fold.
    /// </summary>
    public static string OpenHref(string path, IQueryCollection query, string key, string? fragment)
    {
        var parts = query
            .Where(q => !string.Equals(q.Key, OpenParam, StringComparison.Ordinal))
            .SelectMany(q => q.Value.Select(v => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(v ?? string.Empty)}"))
            .ToList();
        var open = query.TryGetValue(OpenParam, out var values)
            ? values.SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList()
            : [];
        if (!open.Contains(key, StringComparer.Ordinal))
            open.Add(key);
        parts.Add($"{OpenParam}={string.Join(",", open.Select(Uri.EscapeDataString))}");
        return path + "?" + string.Join("&", parts) + (fragment is null ? "" : "#" + fragment);
    }
}
