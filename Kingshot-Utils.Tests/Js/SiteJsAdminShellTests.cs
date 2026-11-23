namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// The owner shell is CSS and <c>details</c> elements, so site.js keeps no nav-row or tab script. The invalid
/// listener still opens a folded settings group whose field fails validation, and the search index poller stays.
/// </summary>
public class SiteJsAdminShellTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string SiteJs => File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "site.js"));

    [Theory]
    [InlineData("admin-cats")]
    [InlineData("shown.bs.tab")]
    [InlineData("data-admin-label")]
    public void Site_js_has_no_nav_row_or_tab_script(string text)
    {
        Assert.DoesNotContain(text, SiteJs);
    }

    [Fact]
    public void Site_js_still_opens_folds_on_invalid_fields_for_both_fold_kinds()
    {
        Assert.Contains("details.admin-fold, details.kc-fold", SiteJs);
    }

    [Fact]
    public void Site_js_keeps_the_search_index_rebuild_poller()
    {
        Assert.Contains("data-rebuild-url", SiteJs);
    }
}
