using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Admin;

public class StyleGuideTests
{
    private static readonly string[] Components =
    [
        "kc-panel",
        "kc-panel--gold",
        "kc-hero",
        "kc-sheen",
        "kc-section-title",
        "kc-btn",
        "kc-btn--ghost",
        "kc-btn--danger",
        "btn-primary",
        "btn-outline-primary",
        "kc-count",
        "kc-count-label",
        "kc-count-value",
        "kc-split",
        "kc-split-us",
        "kc-split-them",
        "kc-feed",
        "kc-feed-row",
        "kc-feed-icon--gold",
        "kc-feed-icon--ember",
        "kc-feed-icon--win",
        "kc-feed-icon--enemy",
        "kc-feed-icon--info",
        "kc-feed-title",
        "kc-feed-meta",
        "kc-tiles",
        "kc-tile",
        "kc-tile-icon--gold",
        "kc-tile-icon--ember",
        "kc-tile-icon--sage",
        "kc-tile-icon--crimson",
        "kc-tile-icon--violet",
        "kc-tile-icon--teal",
        "kc-chip",
        "kc-live",
        "kc-code",
        "kc-ember-field",
        "table",
        "form-control",
        "notice",
        "kc-rise",
        "kc-slide",
        "kc-sheen",
        "kc-pulse",
        "kc-bob",
        "kc-glint",
        "kc-ember",
        "kc-pager",
        "kc-pager-link",
        "kc-fold",
    ];

    [Fact]
    public async Task Owner_sees_every_component_in_english_and_arabic()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var res = await owner.GetAsync("/admin/style");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();

        var missing = Components
            .Where(name => !Regex.IsMatch(html, $@"class=""[^""]*(?<![\w-]){Regex.Escape(name)}(?![\w-])[^""]*"""))
            .ToList();
        Assert.True(missing.Count == 0, "missing: " + string.Join(", ", missing));
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("--kc-delay:", html);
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
        Assert.Matches("kc-pager-link kc-pager-edge kc-pager-flip is-disabled\" aria-disabled=\"true\"", first);

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arabic = await (await owner.GetAsync("/admin/style?sgpage=3&keep=1")).Content.ReadAsStringAsync();
        Assert.Contains("الصفوف 51–75 من 312", arabic);
        Assert.Contains("class=\"kc-pager-link kc-pager-edge kc-pager-flip\"", arabic);

        // The arrows are glyphs that the browser would mirror in RTL text; dir="ltr" keeps the CSS flip the only mirroring.
        AssertEdgesAreLtr(arabic, 8); // two pagers on this page
        AssertEdgesAreLtr(first, 8);
    }

    private static void AssertEdgesAreLtr(string html, int expected)
    {
        var tags = Regex.Matches(html, "<(?:a|span) class=\"kc-pager-link kc-pager-edge[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(expected, tags.Count);
        Assert.All(tags, t => Assert.Contains("dir=\"ltr\"", t));
    }

    [Fact]
    public async Task Fold_sample_shows_open_closed_and_lazy_folds()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.Contains("<details class=\"kc-panel kc-fold\"", html);
        Assert.Contains("class=\"kc-fold-head\"", html);
        Assert.Contains("class=\"kc-fold-body\"", html);
        Assert.Matches("<details class=\"kc-panel kc-fold\" open", html);
        Assert.Contains("href=\"?open=", html);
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
