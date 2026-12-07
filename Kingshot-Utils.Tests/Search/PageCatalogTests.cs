using Kingshot_Utils.Admin;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Search;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Search;

public class PageCatalogTests
{
    private static readonly IStringLocalizer L = new ResourceManagerStringLocalizerFactory(
        Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }),
        NullLoggerFactory.Instance
    ).Create(typeof(SharedResource));

    private static string? Text(string key, string lang) => PageCatalog.TextIn(L, key, lang);

    private static IReadOnlyList<PageRow> Find(string q, IEnumerable<PageRow>? rows = null) =>
        PageCatalog.Match(q, rows ?? PageCatalog.Rows, Text, 20);

    [Fact]
    public void Every_menu_item_has_a_row()
    {
        var hrefs = PageCatalog.Rows.Select(r => r.Href).ToHashSet();
        foreach (var link in SiteNavigation.Build(new HashSet<string>(), true).SelectMany(t => t.Links))
            Assert.Contains(link.Href, hrefs);
        // The Me menu's pages too (its Admin row is the admin sections).
        foreach (var me in SiteNavigation.MeMenu(signedIn: true, isOwner: true).Where(m => m.Key != "me.admin"))
            Assert.Contains(me.Href, hrefs);
        // The pages this PR added are findable.
        foreach (var href in new[] { "/appearance", "/intel", "/intel/compare" })
            Assert.Contains(href, hrefs);
    }

    [Fact]
    public void Every_admin_section_has_a_row_with_the_menus_staff_or_owner_split()
    {
        foreach (var section in AdminNavigation.Categories.SelectMany(c => c.Sections))
        {
            var row = Assert.Single(PageCatalog.Rows, r => r.Href == section.Href);
            Assert.Equal(section.Staff ? PageAudience.Staff : PageAudience.Owner, row.Audience);
            Assert.Equal(!section.Staff, AdminOwnerOnly.IsOwnerOnlyHref(section.Href));
        }
    }

    [Fact]
    public void Every_row_has_a_label_and_search_words_in_both_languages()
    {
        foreach (var row in PageCatalog.Rows)
        foreach (var lang in PageCatalog.Languages)
        {
            Assert.False(string.IsNullOrWhiteSpace(Text(row.LabelKey, lang)), row.LabelKey + " " + lang);
            Assert.NotEmpty(PageCatalog.WordsOf(row, Text, lang));
            Assert.NotEqual("Page." + row.Key + ".Words", Text("Page." + row.Key + ".Words", lang));
        }

        Assert.Equal(PageCatalog.Rows.Count, PageCatalog.Rows.Select(r => r.Key).Distinct().Count());
    }

    [Fact]
    public void Gated_rows_name_a_real_feature()
    {
        foreach (var row in PageCatalog.Rows.Where(r => r.Gate is not null))
        {
            Assert.NotNull(FeatureCatalog.Find(row.Gate));
            if (row.OrGate is not null)
                Assert.NotNull(FeatureCatalog.Find(row.OrGate));
        }
    }

    [Theory]
    [InlineData("kvk", "kvk")]
    [InlineData("code", "gift-codes")]
    [InlineData("codes", "gift-codes")]
    [InlineData("gift", "gift-codes")]
    [InlineData("redeem", "gift-codes")]
    [InlineData("rewards", "gift-codes")]
    [InlineData("كود", "gift-codes")]
    [InlineData("رموز", "gift-codes")]
    [InlineData("هدايا", "gift-codes")]
    [InlineData("matchups", "pairings")]
    [InlineData("قرعة", "pairings")]
    [InlineData("upgrade", "advisor")]
    [InlineData("مستشار", "advisor")]
    [InlineData("bear", "bear-hunt")]
    [InlineData("compare pl", "compare-players")]
    public void A_query_in_either_language_finds_the_page_first(string query, string key)
    {
        var rows = PageCatalog.Rows.Where(r => r.Audience != PageAudience.Staff && r.Audience != PageAudience.Owner);
        Assert.Equal(key, Find(query, rows)[0].Key);
    }

    [Fact]
    public void An_arabic_visitor_typing_kvk_finds_kvk()
    {
        var saved = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ar");
            Assert.Contains(Find("kvk"), r => r.Key == "kvk");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = saved;
        }
    }

    [Fact]
    public void Match_respects_the_take_limit_and_blank_queries()
    {
        Assert.Empty(Find("   "));
        Assert.Single(PageCatalog.Match("a", PageCatalog.Rows, Text, 1));
    }

    [Theory]
    [InlineData(PageAudience.Everyone, false, false, false, true)]
    [InlineData(PageAudience.SignedIn, false, false, false, false)]
    [InlineData(PageAudience.SignedIn, true, false, false, true)]
    [InlineData(PageAudience.SignedOut, true, false, false, false)]
    [InlineData(PageAudience.SignedOut, false, false, false, true)]
    [InlineData(PageAudience.Staff, true, false, false, false)]
    [InlineData(PageAudience.Staff, true, true, false, true)]
    [InlineData(PageAudience.Owner, true, true, false, false)]
    [InlineData(PageAudience.Owner, true, true, true, true)]
    [InlineData(PageAudience.Staff, true, true, true, true)]
    public void Audience_rules(PageAudience audience, bool signedIn, bool staff, bool owner, bool expected) =>
        Assert.Equal(expected, PageCatalog.AudienceAllows(audience, signedIn, staff, owner));

    [Fact]
    public void Owner_only_admin_rows_are_hidden_from_members_and_managers()
    {
        var owner = PageCatalog.Rows.Single(r => r.Key == "admin-keys");
        var staff = PageCatalog.Rows.Single(r => r.Key == "admin-status");
        Assert.False(PageCatalog.AudienceAllows(owner.Audience, true, false, false));
        Assert.False(PageCatalog.AudienceAllows(owner.Audience, true, true, false));
        Assert.True(PageCatalog.AudienceAllows(staff.Audience, true, true, false));
        Assert.False(PageCatalog.AudienceAllows(staff.Audience, true, false, false));
    }

    [Fact]
    public void The_leaderboards_row_opens_a_real_board_and_has_no_browse_other_gate()
    {
        var row = PageCatalog.Rows.Single(r => r.Key == "boards");
        var slug = row.Href.Split('/')[^1];
        Assert.Contains(Kingshot_Utils.MightPulse.LeaderboardCatalog.All, b => b.Slug == slug);
        Assert.Equal("/kingdoms/{kid}/boards/" + slug, row.Href);
        // The home kingdom is exempt from kingdom.browse-other, so the row is checked per kingdom in SiteSearch, not by a feature gate.
        Assert.Null(row.Gate);
    }
}
