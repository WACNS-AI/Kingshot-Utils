using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 style guide (/admin/style) is the one page that shows the whole design system, so it must show every component in every
/// theme: five panels, each a section with its own data-theme, each holding the root class of every component.
/// </summary>
public class StyleGuideTests
{
    private static readonly string[] Themes = ["night", "day", "ember", "jade", "contrast"];

    /// <summary>The root class (or state class) of every v2 component and variant the guide must show.</summary>
    private static readonly string[] Components =
    [
        "k-btn",
        "k-btn--filled",
        "k-btn--glass",
        "k-btn--plain",
        "k-btn--sm",
        "k-chip",
        "k-badge",
        "k-badge--win",
        "k-badge--loss",
        "k-badge--warn",
        "k-badge--info",
        "k-avatar",
        "k-crest",
        "k-field",
        "k-input",
        "k-select",
        "k-field-error",
        "k-check",
        "k-switch",
        "k-seg",
        "k-card",
        "k-card--glass",
        "k-card--hero",
        "k-stat",
        "k-brief",
        "k-brief__card",
        "k-icon-tile",
        "k-ring",
        "k-spark",
        "k-row",
        "k-notice--info",
        "k-notice--success",
        "k-notice--warn",
        "k-notice--error",
        "k-empty",
        "k-skel",
        "k-table",
        "k-table-wrap",
        "k-sort",
        "k-tabs",
        "k-chart",
        "k-fold",
        "k-pager",
        "k-sheet",
    ];

    private static async Task<string> GetAsync(string path, bool arabic = false)
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);
        if (arabic)
            owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        return await (await owner.GetAsync(path)).Content.ReadAsStringAsync();
    }

    /// <summary>The markup of each theme panel, by theme id (a panel runs to the start of the next one).</summary>
    private static Dictionary<string, string> PanelsOf(string html)
    {
        var starts = Regex.Matches(html, "<section class=\"k-sg-panel\" data-theme=\"(\\w+)\"").ToList();
        var result = new Dictionary<string, string>();
        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].Index : html.Length;
            result[starts[i].Groups[1].Value] = html[starts[i].Index..end];
        }
        return result;
    }

    private static bool HasClass(string markup, string name) =>
        Regex.IsMatch(markup, $@"class=""[^""]*(?<![\w-]){Regex.Escape(name)}(?![\w-])[^""]*""");

    [Fact]
    public async Task Style_guide_shows_every_component_in_every_theme()
    {
        var panels = PanelsOf(await GetAsync("/admin/style?theme=all"));

        Assert.Equal(Themes, panels.Keys);
        foreach (var (theme, markup) in panels)
        {
            var missing = Components.Where(c => !HasClass(markup, c)).ToList();
            Assert.True(missing.Count == 0, $"{theme} panel is missing: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public async Task Style_guide_shows_the_same_in_arabic()
    {
        var panels = PanelsOf(await GetAsync("/admin/style?theme=all", arabic: true));

        Assert.Equal(Themes, panels.Keys);
        foreach (var (theme, markup) in panels)
        {
            var missing = Components.Where(c => !HasClass(markup, c)).ToList();
            Assert.True(missing.Count == 0, $"{theme} panel (ar) is missing: {string.Join(", ", missing)}");
        }
    }

    [Theory]
    [InlineData("night")]
    [InlineData("contrast")]
    public async Task One_theme_can_be_shown_alone(string theme)
    {
        var panels = PanelsOf(await GetAsync("/admin/style?theme=" + theme));

        Assert.Equal([theme], panels.Keys);
        Assert.Contains($"href=\"?theme={theme}\"", await GetAsync("/admin/style?theme=" + theme));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?theme=auto")]
    [InlineData("?theme=Night")]
    [InlineData("?theme=nope")]
    public async Task By_default_and_for_an_unknown_theme_night_is_shown(string query) =>
        Assert.Equal(["night"], PanelsOf(await GetAsync("/admin/style" + query)).Keys);

    [Fact]
    public async Task The_switcher_marks_the_shown_theme_and_the_page_header_leads()
    {
        var all = await GetAsync("/admin/style?theme=all");
        Assert.Contains("<header class=\"k-page-header k-page-header--tuck\">", all);
        Assert.Matches("class=\"k-chip is-active\" href=\"\\?theme=all\" aria-current=\"true\"", all);

        var jade = await GetAsync("/admin/style?theme=jade");
        var night = await GetAsync("/admin/style");
        Assert.Matches("class=\"k-chip is-active\" href=\"\\?theme=night\" aria-current=\"true\"", night);

        Assert.Matches("class=\"k-chip is-active\" href=\"\\?theme=jade\" aria-current=\"true\"", jade);
        Assert.DoesNotMatch("class=\"k-chip is-active\" href=\"\\?theme=all\"", jade);
    }

    [Fact]
    public async Task The_page_uses_no_old_kc_components()
    {
        var body = Regex.Match(await GetAsync("/admin/style"), "<main.*</main>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(body);
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", body);
    }
}
