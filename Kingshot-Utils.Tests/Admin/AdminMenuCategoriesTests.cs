using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Manager;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>S8-a: the final admin menu (categories, Monitoring and Settings split, Find a page) for the owner and for a manager.</summary>
public class AdminMenuCategoriesTests
{
    [Fact]
    public void Monitoring_and_settings_are_split()
    {
        var monitoring = AdminNavigation.Categories.Single(c => c.Id == "monitoring").Sections.Select(s => s.Id).ToList();
        Assert.Equal(["status", "traffic", "featureuse", "feedback", "errors", "logs", "sitelog", "audit"], monitoring);
        var settings = AdminNavigation.Categories.Single(c => c.Id == "site").Sections.Select(s => s.Id).ToList();
        Assert.Equal(["settings", "allsettings", "controls", "password", "blocking", "languages", "style"], settings);
        Assert.Equal(["overview"], AdminNavigation.Categories.Single(c => c.Id == "overview").Sections.Select(s => s.Id).ToList());
    }

    [Fact]
    public void Staff_categories_never_hold_an_owner_only_page_or_an_empty_category()
    {
        foreach (var c in AdminNavigation.StaffCategories)
        {
            Assert.NotEmpty(c.Sections);
            foreach (var s in c.Sections)
            {
                Assert.True(s.Staff, s.Id);
                Assert.False(AdminOwnerOnly.IsOwnerOnlyHref(s.Href), s.Href);
            }
        }
        Assert.DoesNotContain(AdminNavigation.StaffCategories.SelectMany(c => c.Sections), s => s.Id is "traffic" or "audit" or "errors" or "logs" or "sitelog");
    }

    [Fact]
    public void All_sections_lists_every_page_once()
    {
        Assert.Equal(AdminNavigation.Categories.Sum(c => c.Sections.Count), AdminNavigation.AllSections.Count());
        Assert.Equal("allianceaccents", AdminSectionLocator.IdFor("/admin/alliances"));
        Assert.Equal("allianceaccents", AdminSectionLocator.IdFor("/admin/alliances/240/ABC/accent"));
        Assert.Equal("style", AdminSectionLocator.IdFor("/admin/style"));
    }

    [Fact]
    public async Task Every_menu_page_opens_for_the_owner_and_the_menu_draws_no_empty_category()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f, adminCookie: true);
        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();
        foreach (var section in AdminNavigation.AllSections)
        {
            Assert.Contains($"data-admin-nav=\"{section.Id}\"", html);
            if (section.Href == "/admin/backup")
                continue;
            var res = await owner.GetAsync(section.Href);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"{section.Href} returned {(int)res.StatusCode}");
        }
        Assert.Contains("data-admin-cat=\"gamedata\"", html); // S2-7b fills it with the game-data tables
        // Notifications now holds the notifier's Channels and Alert types pages (S6-1), so its category is drawn.
        Assert.Contains("data-admin-cat=\"notifications\"", html);
        Assert.Contains("data-admin-cat=\"monitoring\"", html);
        Assert.Contains("data-admin-find", html);
        // Every link carries its label for Find a page.
        Assert.Matches("data-admin-nav=\"traffic\" data-find=\"traffic\"", html);
    }

    [Fact]
    public async Task A_manager_menu_has_no_link_to_an_owner_only_page_and_still_has_find()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var identity = new Kingshot_Utils.Features.Accounts.ExternalIdentity("Google", "mgr-s8a", "Manager Mona", null, false, null);
        var accounts = f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.AccountService>();
        var created = (Kingshot_Utils.Features.Accounts.SignInOutcome.Created)await accounts.SignInExternalAsync(identity);
        await accounts.SetManagerAsync(created.User.Id, true);
        var mgr = await UserSession.SignedInAsync(f, identity);

        var html = await (await mgr.GetAsync("/admin/status")).Content.ReadAsStringAsync();
        var nav = Regex.Match(html, "<nav class=\"k-adm-nav\".*?</nav>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(nav);
        Assert.Contains("data-admin-find", nav);
        foreach (var href in Regex.Matches(nav, "href=\"(/admin[^\"]*)\"").Select(m => m.Groups[1].Value))
            Assert.False(AdminOwnerOnly.IsOwnerOnlyHref(href), href);
        foreach (var id in new[] { "traffic", "audit", "errors", "logs", "sitelog", "users", "claims", "keys", "blocking", "password" })
            Assert.DoesNotContain($"data-admin-nav=\"{id}\"", nav);
        Assert.Contains("data-admin-nav=\"status\"", nav);
        Assert.Contains("data-admin-nav=\"allianceaccents\"", nav);
        Assert.Contains("data-admin-nav=\"style\"", nav);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/alliances")).StatusCode);
    }

    [Fact]
    public async Task The_find_box_can_be_turned_off_in_settings()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f, adminCookie: true);
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AdminMenuFind = false });
        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-admin-find", html);
        Assert.Contains("data-admin-nav=\"overview\"", html);
    }

    [Fact]
    public async Task Alliance_colours_page_has_an_empty_state_and_refuses_an_unknown_alliance()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f, adminCookie: true);
        var html = await (await owner.GetAsync("/admin/alliances")).Content.ReadAsStringAsync();
        Assert.Contains("data-accents-empty", html);
        Assert.Contains("No alliance has a colour yet.", html);
        var res = await owner.GetAsync("/admin/alliances/open?kid=999&tag=NOPE");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/admin/alliances?error=unknown", res.Headers.Location!.OriginalString);
        var back = await (await owner.GetAsync(res.Headers.Location!.OriginalString)).Content.ReadAsStringAsync();
        Assert.Contains("not in the search index yet", back);
        Assert.Contains("value=\"NOPE\"", back);
        var bad = await owner.GetAsync("/admin/alliances/open?kid=x&tag=");
        Assert.StartsWith("/admin/alliances?error=invalid", bad.Headers.Location!.OriginalString);
        Assert.Contains("data-admin-error=\"InvalidAlliance\"", await (await owner.GetAsync(bad.Headers.Location!.OriginalString)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_read_only_manager_can_open_an_alliance_and_keeps_the_open_form()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var identity = new Kingshot_Utils.Features.Accounts.ExternalIdentity("Google", "mgr-s8a-open", "Manager Mona", null, false, null);
        var accounts = f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.AccountService>();
        var created = (Kingshot_Utils.Features.Accounts.SignInOutcome.Created)await accounts.SignInExternalAsync(identity);
        await accounts.SetManagerAsync(created.User.Id, true);
        var mgr = await UserSession.SignedInAsync(f, identity);

        var html = await (await mgr.GetAsync("/admin/alliances")).Content.ReadAsStringAsync();
        Assert.Contains("data-alliance-accent-open", html);
        var res = await mgr.GetAsync("/admin/alliances/open?kid=999&tag=NOPE");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/admin/alliances?error=unknown", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Pager_links_after_a_lookup_error_point_at_the_list_not_the_open_endpoint()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f, adminCookie: true);
        var html = await (await owner.GetAsync("/admin/alliances?error=unknown&kid=1&tag=A&page=1")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("/admin/alliances/open", html.Replace("action=\"/admin/alliances/open\"", ""));
    }
}
