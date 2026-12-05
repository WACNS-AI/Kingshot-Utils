using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Paging;
using Kingshot_Utils.TagHelpers;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 data and overlay components (Task 0.8): the k-table and k-sort-header tag helpers (run directly, no site) and the
/// pager, tabs, sheet, chart frame and fold partials (rendered through the real Razor engine of a test site).
/// </summary>
public class DataComponentTests
{
    private const string Roster =
        "<thead><tr><th>Name</th><th><k>Power</k> <span>total</span></th><th colspan=\"2\">Kills &amp; deaths</th></tr></thead>"
        + "<tbody><tr><th>Ana</th><td>10</td><td>3</td><td>4</td></tr><tr><th>Bo</th><td data-label=\"Mine\">20</td><td>5</td><td>6</td></tr></tbody>";

    [Fact]
    public async Task Table_has_caption_and_scoped_headers()
    {
        var html = await RenderTableAsync(new KTableTagHelper { Caption = "Alliance <roster>" }, Roster);

        Assert.StartsWith("<div class=\"k-table-wrap\"><table", html);
        Assert.Contains("class=\"k-table k-table--stack\"", html);
        Assert.Contains("<caption class=\"k-table-caption\">Alliance &lt;roster&gt;</caption>", html);
        Assert.Equal(3, Regex.Matches(html, "<th role=\"columnheader\" scope=\"col\"").Count);
        Assert.Contains("<th role=\"rowheader\" scope=\"row\">Ana</th>", html);
        Assert.Contains("role=\"table\"", html);
        Assert.DoesNotContain("data-sortable", html);
    }

    [Fact]
    public async Task Table_without_a_caption_or_with_an_unknown_stack_width_is_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderTableAsync(new KTableTagHelper(), Roster));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderTableAsync(new KTableTagHelper { Caption = "x", StackBelow = 500 }, Roster));
    }

    [Fact]
    public async Task Table_options_become_classes()
    {
        var sticky = await RenderTableAsync(new KTableTagHelper { Caption = "x", Sticky = true, StackBelow = 640 }, Roster);
        Assert.Contains("k-table-wrap k-table-wrap--sticky", sticky);
        Assert.Contains("k-table k-table--sticky k-table--stack", sticky);

        var never = await RenderTableAsync(new KTableTagHelper { Caption = "x", StackBelow = 0 }, Roster);
        Assert.DoesNotContain("k-table--stack", never);
    }

    [Fact]
    public void Stacked_cells_carry_labels()
    {
        var html = KTableTagHelper.Annotate(Roster);

        // Head names come from the last head row, tags stripped and entities decoded; colspan covers two columns (the second has no name).
        Assert.Contains("<td data-label=\"Power total\">10</td>", html);
        Assert.Contains("<td data-label=\"Kills &amp; deaths\">3</td>", html);
        Assert.Contains("<td>4</td>", html);
        // A label the markup wrote is kept; the row header is the card's title and carries none.
        Assert.Contains("<td data-label=\"Mine\">20</td>", html);
        Assert.DoesNotContain("<th scope=\"row\" data-label", html);
        // Head cells are never labelled.
        Assert.DoesNotContain("<th scope=\"col\" data-label", html);
    }

    [Fact]
    public void Stacked_labels_follow_a_colspan_in_the_body_too()
    {
        var html = KTableTagHelper.Annotate(
            "<thead><tr><th>A</th><th>B</th><th>C</th></tr></thead><tbody><tr><td colspan=\"2\">wide</td><td>last</td></tr></tbody>"
        );
        Assert.Contains("<td data-label=\"A\" colspan=\"2\">wide</td>", html);
        Assert.Contains("<td data-label=\"C\">last</td>", html);
    }

    [Fact]
    public async Task Sort_header_sets_aria_sort()
    {
        // Server mode: the query says power, ascending.
        var sorted = await RenderSortAsync(new KSortHeaderTagHelper { By = "power", Kind = "num" }, "?sort=power&dir=asc&page=3&q=ana");
        Assert.StartsWith("<th", sorted);
        Assert.Contains("aria-sort=\"ascending\"", sorted);
        Assert.Contains("scope=\"col\"", sorted);
        // Clicking the sorted column reverses it, keeps the filter, drops the page.
        Assert.Contains("href=\"/roster?q=ana&amp;sort=power&amp;dir=desc\"", sorted);

        var other = await RenderSortAsync(new KSortHeaderTagHelper { By = "name" }, "?sort=power&dir=asc");
        Assert.Contains("aria-sort=\"none\"", other);
        Assert.Contains("href=\"/roster?sort=name&amp;dir=asc\"", other); // text sorts A to Z first

        var descending = await RenderSortAsync(new KSortHeaderTagHelper { By = "power", Kind = "num", IsDefault = true }, "");
        Assert.Contains("aria-sort=\"descending\"", descending); // the default column, numbers high to low
        Assert.Contains("dir=asc", descending);

        var first = await RenderSortAsync(new KSortHeaderTagHelper { By = "rank", Kind = "num", First = "ascending" }, "?sort=rank");
        Assert.Contains("aria-sort=\"ascending\"", first);
    }

    [Fact]
    public async Task Sort_header_without_by_writes_the_client_sort_markup_of_kc_sort()
    {
        var html = await RenderSortAsync(new KSortHeaderTagHelper { Kind = "num", First = "ascending" }, "");

        Assert.Contains("data-sort=\"num\"", html);
        Assert.Contains("data-sort-first=\"ascending\"", html);
        Assert.Contains("aria-sort=\"none\"", html);
        Assert.Contains("<button type=\"button\" class=\"k-sort\"><span>Power</span><svg class=\"k-sort-icon\"", html);
    }

    [Fact]
    public async Task Sort_header_asks_the_page_for_the_sort_module()
    {
        var http = new DefaultHttpContext();
        var helper = new KSortHeaderTagHelper
        {
            Kind = "num",
            ViewContext = new ViewContext { HttpContext = http, ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) },
        };
        await helper.ProcessAsync(Context(), Output("k-sort-header", new TagHelperAttributeList(), "Power"));

        Assert.Equal([Kingshot_Utils.Features.PageModules.Sort], Kingshot_Utils.Features.PageModules.Used(http));
    }

    [Fact]
    public async Task Table_gets_roles_on_every_group_row_and_cell_and_keeps_a_role_the_markup_gives()
    {
        var html = await RenderTableAsync(
            new KTableTagHelper { Caption = "Roster" },
            "<thead><tr><th scope=\"col\">Player</th><th>Power</th></tr></thead>"
                + "<tbody><tr><th scope=\"row\">A</th><td>1</td></tr><tr role=\"presentation\"><td>2</td></tr></tbody>"
                + "<tfoot><tr><th scope=\"row\">Total</th><td>3</td></tr></tfoot>"
        );

        Assert.Contains("role=\"table\"", html);
        Assert.Contains("<thead role=\"rowgroup\">", html);
        Assert.Contains("<tbody role=\"rowgroup\">", html);
        Assert.Contains("<tfoot role=\"rowgroup\">", html);
        Assert.Contains("role=\"columnheader\"", html);
        Assert.Contains("<th role=\"rowheader\" scope=\"row\">Total</th>", html);
        Assert.Contains("<tr role=\"presentation\"><td role=\"cell\"", html);
        Assert.Equal(3, Regex.Matches(html, "<tr role=\"row\">").Count);
    }

    [Fact]
    public void Table_roles_leave_a_nested_table_alone()
    {
        var html = KTableTagHelper.AddRoles("<tbody><tr><td><table><tr><td>inner</td></tr></table></td><td>after</td></tr></tbody>");
        Assert.Contains("<table><tr><td>inner</td></tr></table>", html);
        Assert.Contains("<td role=\"cell\">after</td>", html);
        Assert.StartsWith("<tbody role=\"rowgroup\"><tr role=\"row\"><td role=\"cell\">", html);
    }

    [Fact]
    public async Task Sort_header_refuses_unknown_kinds_and_directions()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderSortAsync(new KSortHeaderTagHelper { Kind = "date" }, ""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderSortAsync(new KSortHeaderTagHelper { First = "up" }, ""));
    }

    [Fact]
    public async Task Pager_is_labelled_nav_with_rel_links()
    {
        using var site = new SiteFactory();
        var vm = PagerVm.For(new Paged<int>([1], Page: 3, Size: 25, Total: 120));

        var html = await RenderAsync(site, "K/_Pager", vm, "?q=ana&page=3");

        Assert.Contains("<nav class=\"k-pager\" aria-label=\"Pages\" data-pager=\"page\">", html);
        Assert.Contains("href=\"/roster?q=ana&amp;page=2\" rel=\"prev\"", html);
        Assert.Contains("href=\"/roster?q=ana&amp;page=4\" rel=\"next\"", html);
        Assert.Contains("aria-current=\"page\"", html);
        Assert.Contains("Rows 51–75 of 120", html);
        Assert.DoesNotContain("kc-pager", html);
    }

    [Fact]
    public async Task Pager_is_absent_for_one_page_and_disables_the_ends()
    {
        using var site = new SiteFactory();
        Assert.True(string.IsNullOrWhiteSpace(await RenderAsync(site, "K/_Pager", new PagerVm(1, 1, 5), "")));

        var html = await RenderAsync(site, "K/_Pager", new PagerVm(1, 4, 100), "");
        Assert.Contains("is-disabled\" aria-disabled=\"true\"", html);
        Assert.DoesNotContain("rel=\"prev\"", html);
        Assert.Contains("rel=\"next\"", html);
    }

    [Fact]
    public async Task Pager_speaks_arabic()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, "K/_Pager", new PagerVm(2, 4, 100), "?page=2", culture: "ar");
        Assert.Contains("aria-label=\"الصفحات\"", html);
    }

    [Fact]
    public async Task Tabs_mark_the_open_one()
    {
        using var site = new SiteFactory();
        var vm = new KTabsVm("Alliance views", [new KTabVm("Roster", "?tab=roster", true, 1200), new KTabVm("Chart", "?tab=chart", false)]);

        var html = await RenderAsync(site, "K/_Tabs", vm, "");

        Assert.Contains("<nav class=\"k-tabs\" aria-label=\"Alliance views\">", html);
        Assert.Contains("class=\"k-tab is-active\" href=\"?tab=roster\" aria-current=\"page\"", html);
        Assert.Contains("class=\"k-tab\" href=\"?tab=chart\">", html);
        Assert.Contains("<span class=\"k-tab-count\">1,200</span>", html);
        Assert.Equal(1, Regex.Matches(html, "aria-current").Count);
    }

    [Fact]
    public async Task Sheet_is_a_dialog_with_close_button()
    {
        using var site = new SiteFactory();
        var vm = new KSheetVm("more", "More", new HtmlString("<p id=\"inside\">hello</p>"));

        var html = await RenderAsync(site, "K/_Sheet", vm, "");

        Assert.Contains("<dialog class=\"k-sheet\" id=\"more\" aria-labelledby=\"more-title\"", html);
        Assert.Contains("data-k-sheet-dialog", html);
        Assert.Contains("<h2 class=\"k-sheet-title\" id=\"more-title\" dir=\"auto\">More</h2>", html);
        // The close control needs no script: a link to "#" (clears :target); sheet.js turns it into dialog.close().
        Assert.Contains("<a class=\"k-sheet-close\" href=\"#\" data-k-sheet-close aria-label=\"Close\"", html);
        Assert.Contains("<p id=\"inside\">hello</p>", html);

        var ar = await RenderAsync(site, "K/_Sheet", vm, "", culture: "ar");
        Assert.Contains("aria-label=\"إغلاق\"", ar);
    }

    [Fact]
    public async Task Chart_frame_names_the_chart_and_offers_the_numbers_as_a_table()
    {
        using var site = new SiteFactory();
        var vm = new KChartFrameVm(
            "power",
            "Power over time",
            new HtmlString("<svg></svg>"),
            "Power rose 12% in a week.",
            new HtmlString("<table></table>"),
            [new KChartKeyVm("You", 1), new KChartKeyVm("Rival", 2)]
        );

        var html = await RenderAsync(site, "K/_ChartFrame", vm, "");

        Assert.Contains("<figure class=\"k-chart\" role=\"group\" aria-labelledby=\"power-title\" aria-describedby=\"power-summary\">", html);
        Assert.Contains("id=\"power-summary\"", html);
        Assert.Contains("<li class=\"k-chart-key\" data-series=\"2\" dir=\"auto\">Rival</li>", html);
        Assert.Contains("<summary class=\"k-chart-data-head\">View as table</summary>", html);

        var bare = await RenderAsync(site, "K/_ChartFrame", new KChartFrameVm("c", "T", new HtmlString("<svg></svg>")), "");
        Assert.DoesNotContain("aria-describedby", bare);
        Assert.DoesNotContain("<details", bare);
        Assert.DoesNotContain("k-chart-legend", bare);
    }

    [Fact]
    public async Task Fold_keeps_the_ListFolds_query_contract()
    {
        using var site = new SiteFactory();
        var body = new HtmlString("<p id=\"rows\">rows</p>");

        // Long list: ListFolds says closed; the fold holds a link that reloads the page with ?open=history, other query kept.
        var closed = KFoldVm.Folded("history", "History", rows: 40, limit: 25, body, loadKey: "history", hint: "40");
        Assert.False(closed.Open);
        var closedHtml = await RenderAsync(site, "K/_Fold", closed, "?sort=power&page=2&open=other");
        Assert.DoesNotContain(" open", Regex.Match(closedHtml, "<details[^>]*>").Value);
        Assert.Contains("href=\"/roster?sort=power&amp;page=2&amp;open=other,history#history\"", closedHtml);
        Assert.DoesNotContain("id=\"rows\"", closedHtml);
        Assert.Contains("Show the list", closedHtml);

        // Short list, or one that needs attention (a filter is active, or ?open=history was asked for): open, rows rendered.
        Assert.True(KFoldVm.Folded("h", "H", 10, 25, body).Open);
        Assert.True(KFoldVm.Folded("h", "H", 40, 25, body, attention: true).Open);
        Assert.True(KFoldVm.IsRequested(new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["open"] = "history" }), "history"));
        Assert.False(KFoldVm.IsRequested(new QueryCollection(), "history"));

        var open = KFoldVm.Folded("history", "History", 40, 25, body, attention: true, loadKey: "history");
        var openHtml = await RenderAsync(site, "K/_Fold", open, "?open=history");
        Assert.Matches("<details id=\"history\" class=\"k-fold\" open=\"open\"", openHtml);
        Assert.Contains("id=\"rows\"", openHtml);
        Assert.DoesNotContain("data-fold-load", openHtml);
    }

    [Fact]
    public async Task Fold_open_keys_form_a_comma_list()
    {
        using var site = new SiteFactory();
        var body = new HtmlString("<p>rows</p>");
        static QueryCollection Query(string open, string? other = null)
        {
            var d = new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["open"] = open };
            if (other is not null)
                d["tab"] = other;
            return new QueryCollection(d);
        }

        // Opening a second closed fold keeps the first; no duplicates; other params kept; single key unchanged.
        Assert.Equal("/p?open=signals,nodata#nodata", KFoldVm.OpenHref("/p", Query("signals"), "nodata", "nodata"));
        Assert.Equal("/p?open=signals#signals", KFoldVm.OpenHref("/p", Query("signals"), "signals", "signals"));
        Assert.Equal("/p?tab=a&open=signals,nodata", KFoldVm.OpenHref("/p", Query("signals", "a"), "nodata", null));
        Assert.Equal("/p?open=history", KFoldVm.OpenHref("/p", new QueryCollection(), "history", null));

        var both = Query("signals,nodata");
        Assert.True(KFoldVm.IsRequested(both, "signals"));
        Assert.True(KFoldVm.IsRequested(both, "nodata"));
        Assert.False(KFoldVm.IsRequested(both, "signal"));

        // A page can replace the generic hint.
        var vm = new KFoldVm("f", "F", false, body, LoadKey: "f", LoadHint: "Signals load on request.");
        var html = await RenderAsync(site, "K/_Fold", vm, "");
        Assert.Contains("Signals load on request.", html);
        Assert.DoesNotContain("This list is long", html);
    }

    [Fact]
    public async Task Fold_without_a_load_key_keeps_its_body_even_when_closed_and_can_be_a_heading()
    {
        using var site = new SiteFactory();
        var vm = new KFoldVm("x", "Section", false, new HtmlString("<p id=\"rows\">rows</p>"), HeadingLevel: 2);

        var html = await RenderAsync(site, "K/_Fold", vm, "");

        Assert.Contains("id=\"rows\"", html);
        Assert.Contains("role=\"heading\" aria-level=\"2\"", html);
        Assert.DoesNotContain("open=\"open\"", html);
    }

    [Fact]
    public void Every_stack_width_the_tag_helper_allows_has_a_css_rule()
    {
        var css = File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "app.css"));
        // One stacking rule set, at the one width the tag helper allows besides "never".
        Assert.Equal([0, 640], KTableTagHelper.StackWidths);
        Assert.Contains("@media (max-width: 639.98px)", css);
        Assert.Contains(".k-table--stack", css);
        foreach (var selector in new[] { ".k-table", ".k-pager", ".k-tabs", ".k-sheet", ".k-chart", ".k-fold" })
            Assert.Contains(selector, css);
    }

    [Fact]
    public void Pager_control_edge_is_the_strong_line()
    {
        var css = File.ReadAllText(Path.Combine(SourceDir, "41-pager.css"));
        var rule = Regex.Match(css, @"\.k-pager-link \{(?<body>[^}]*)\}").Groups["body"].Value;
        Assert.Contains("border: 1px solid var(--k-line-strong)", rule);
    }

    [Fact]
    public void Stacked_table_keeps_the_sort_heads_reachable_and_every_head_in_the_accessibility_tree()
    {
        var css = File.ReadAllText(Path.Combine(SourceDir, "40-table.css"));
        var stacked = css[css.IndexOf("@media (max-width: 639.98px)", StringComparison.Ordinal)..];
        // The head becomes a visible bar of the sortable heads; a head without a sort control is hidden by sight only, so the
        // cells keep their column header for a screen reader (display: none or visibility: hidden would drop it).
        var rule = Regex.Match(stacked, @"\.k-table--stack thead th:not\(\[aria-sort\]\) \{(?<body>[^}]*)\}").Groups["body"].Value;
        Assert.Contains("clip-path: inset(50%)", rule);
        Assert.Contains("position: absolute", rule);
        Assert.DoesNotContain("display: none", stacked);
        Assert.DoesNotContain("visibility: hidden", stacked);
    }

    [Fact]
    public async Task Sort_header_treats_an_empty_sort_as_absent()
    {
        var html = await RenderSortAsync(new KSortHeaderTagHelper { By = "power", Kind = "num", IsDefault = true }, "?sort=");
        Assert.Contains("aria-sort=\"descending\"", html);
    }

    [Fact]
    public async Task Pager_disabled_edge_is_a_disabled_link()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, "K/_Pager", new PagerVm(1, 4, 100), "");
        Assert.Contains("<span role=\"link\" class=\"k-pager-link k-pager-edge k-pager-flip is-disabled\" aria-disabled=\"true\"", html);
    }

    [Fact]
    public void Active_tab_underline_is_not_clipped_by_the_scrolling_list()
    {
        var css = File.ReadAllText(Path.Combine(SourceDir, "42-tabs.css"));
        Assert.DoesNotContain("inset-block-end: -", css);
    }

    private static string SourceDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");

    // ---- helpers ----

    private static async Task<string> RenderTableAsync(KTableTagHelper helper, string inner)
    {
        var output = Output("k-table", new TagHelperAttributeList(), inner);
        await helper.ProcessAsync(Context(), output);
        return Html(output.PreElement) + $"<{output.TagName} {Attributes(output)}>" + Html(output.Content) + $"</{output.TagName}>" + Html(output.PostElement);
    }

    private static async Task<string> RenderSortAsync(KSortHeaderTagHelper helper, string queryString)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/roster";
        http.Request.QueryString = new QueryString(queryString);
        helper.ViewContext = new ViewContext
        {
            HttpContext = http,
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()),
        };
        var output = Output("k-sort-header", new TagHelperAttributeList(), "Power");
        await helper.ProcessAsync(Context(), output);
        return $"<{output.TagName} {Attributes(output)}>" + Html(output.Content) + $"</{output.TagName}>";
    }

    private static string Attributes(TagHelperOutput output) =>
        string.Join(' ', output.Attributes.Select(a => $"{a.Name}=\"{HtmlEncoder.Default.Encode(a.Value?.ToString() ?? "")}\""));

    private static TagHelperContext Context() => new(new TagHelperAttributeList(), new Dictionary<object, object>(), "id");

    private static TagHelperOutput Output(string tag, TagHelperAttributeList attributes, string childHtml) =>
        new(
            tag,
            attributes,
            (_, _) =>
            {
                var content = new DefaultTagHelperContent();
                content.SetHtmlContent(childHtml);
                return Task.FromResult<TagHelperContent>(content);
            }
        );

    private static string Html(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    /// <summary>Renders a shared partial through the site's Razor engine, as a GET of /roster with the given query string.</summary>
    private static async Task<string> RenderAsync(SiteFactory site, string partial, object model, string queryString, string culture = "en")
    {
        using var scope = site.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Path = "/roster";
        http.Request.QueryString = new QueryString(queryString);
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
        var found = engine.GetView(null, $"~/Views/Shared/{partial}.cshtml", isMainPage: false);
        Assert.True(found.Success, $"partial {partial} was not found");

        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            await using var writer = new StringWriter();
            var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
            var context = new ViewContext(
                actionContext,
                found.View,
                viewData,
                new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()),
                writer,
                new HtmlHelperOptions()
            );
            await found.View.RenderAsync(context);
            return writer.ToString();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}
