using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The owner's style guide (/admin/style): its pager and fold samples, its two languages and who may open it. The component-by-theme check is in V2.StyleGuideTests.</summary>
public class StyleGuideTests
{
    private const int Panels = 1; // the default view shows night alone

    [Fact]
    public async Task Owner_gets_the_page_in_english_and_in_arabic()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var res = await owner.GetAsync("/admin/style");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var english = await res.Content.ReadAsStringAsync();
        Assert.Contains("<h1 class=\"k-page-title\" dir=\"auto\">Style guide</h1>", english);
        Assert.Contains("lang=\"en\"", english);

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arabic = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.Contains("<h1 class=\"k-page-title\" dir=\"auto\">دليل الأسلوب</h1>", arabic);
        Assert.Contains("dir=\"rtl\"", arabic);
        Assert.Contains("الأزرار", arabic);
    }

    [Fact]
    public async Task Pager_sample_keeps_other_parameters_and_works_twice()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style?sgpage=3&keep=1")).Content.ReadAsStringAsync();
        Assert.Contains("Rows 51–75 of 312", html);
        var prev = Regex.Match(html, "<a [^>]*rel=\"prev\"[^>]*>").Value;
        Assert.Contains("href=\"/admin/style?keep=1&amp;sgpage=2\"", prev);
        Assert.Matches("aria-current=\"page\"[^>]*>3<", html);
        Assert.Contains("/admin/style?keep=1&amp;sgpage=4", html);
        Assert.Contains("/admin/style?sgpage=3&amp;keep=1&amp;sgother=2", html);

        var first = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("rel=\"prev\"", first);
        Assert.Matches("k-pager-link k-pager-edge k-pager-flip is-disabled\" aria-disabled=\"true\"", first);

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arabic = await (await owner.GetAsync("/admin/style?sgpage=3&keep=1")).Content.ReadAsStringAsync();
        Assert.Contains("الصفوف 51–75 من 312", arabic);
        Assert.Contains("class=\"k-pager-link k-pager-edge k-pager-flip\"", arabic);

        // The arrows are glyphs that the browser would mirror in RTL text; dir="ltr" keeps the CSS flip the only mirroring.
        // Two pagers per panel, four arrows each.
        AssertEdgesAreLtr(arabic, Panels * 2 * 4);
        AssertEdgesAreLtr(first, Panels * 2 * 4);
    }

    private static void AssertEdgesAreLtr(string html, int expected)
    {
        var tags = Regex.Matches(html, @"<(?:a|span)\b[^>]*class=""k-pager-link k-pager-edge[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(expected, tags.Count);
        Assert.All(tags, t => Assert.Contains("dir=\"ltr\"", t));
    }

    [Fact]
    public async Task Ids_are_unique_across_the_five_panels()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style?theme=all")).Content.ReadAsStringAsync();
        var ids = Regex.Matches(html, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        var duplicates = ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(duplicates.Count == 0, "ids used twice: " + string.Join(", ", duplicates));
    }

    [Fact]
    public async Task Fold_sample_shows_open_closed_and_lazy_folds()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.Contains("class=\"k-fold-head\"", html);
        Assert.Contains("class=\"k-fold-body\"", html);
        Assert.Matches("<details id=\"sg-night-fold-open\" class=\"k-fold\" open", html);
        Assert.Matches("<details id=\"sg-night-fold-closed\" class=\"k-fold\">", html);
        Assert.Contains("href=\"/admin/style?open=lazy-sample#sg-night-fold-lazy\"", html);

        var opened = await (await owner.GetAsync("/admin/style?open=lazy-sample")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-fold-load", opened.Split("sg-night-fold-lazy")[0]);
    }

    [Fact]
    public async Task Anonymous_gets_what_other_owner_pages_give()
    {
        using var factory = new SiteFactory();
        var anon = new AdminSession(factory);

        var other = await anon.GetAsync("/admin/traffic");
        var style = await anon.GetAsync("/admin/style");

        Assert.Equal(HttpStatusCode.Redirect, style.StatusCode);
        Assert.Equal(other.StatusCode, style.StatusCode);
        Assert.Equal("/signin", style.Headers.Location!.OriginalString.Split('?')[0]);
        Assert.Equal(other.Headers.Location!.OriginalString.Split('?')[0], style.Headers.Location.OriginalString.Split('?')[0]);
        Assert.Contains("returnUrl=%2Fadmin%2Fstyle", style.Headers.Location.OriginalString);
    }
}
