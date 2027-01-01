using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.Manager;

/// <summary>What the admin pages look like to someone who may look but not change: no working change controls, no links that lead to a 403.</summary>
public partial class ManagerReadOnlyViewTests
{
    private static readonly string[] StaffPages =
    [
        "/admin",
        "/admin/status",
        "/admin/events",
        "/admin/event-types",
        "/admin/bear-hunt",
        "/admin/gift-codes",
        "/admin/gift-redeem",
        "/admin/gift-redeem/proxies",
        "/admin/gift-redeem/exits",
        "/admin/gift-redeem/limits",
        "/admin/usage",
        "/admin/quota",
        "/admin/kingdom-feeds",
        "/admin/game-data",
        "/admin/game-data/building-costs",
        "/admin/crawler",
        "/admin/data",
        "/admin/history",
        "/admin/settings",
        "/admin/controls",
    ];

    [GeneratedRegex("<form\\b[^>]*method=\"post\"[^>]*>")]
    private static partial Regex PostForm();

    [GeneratedRegex("href=\"/admin/(?:claims|keys|api-accounts|errors|site-log|backup)\\b[^\"]*\"")]
    private static partial Regex OwnerOnlyLink();

    private static async Task<UserSession> ManagerAsync(SiteFactory f)
    {
        var identity = new ExternalIdentity("Google", "mgr-view", "Manager Mona", null, false, null);
        var created = (SignInOutcome.Created)await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(identity);
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(created.User.Id, true);
        return await UserSession.SignedInAsync(f, identity);
    }

    private static Task SetCanChangeAsync(SiteFactory f, bool canChange) =>
        f.Services.GetRequiredService<ManagerAccess>().SetSwitchesAsync(true, canChange);

    /// <summary>The POST forms that act on the admin area (the shell's language and theme forms post elsewhere and stay).</summary>
    private static List<string> Forms(string html) =>
        PostForm().Matches(html).Select(m => m.Value).Where(v => v.Contains("action=\"/admin", StringComparison.Ordinal)).ToList();

    /// <summary>The markup of the admin POST forms only (everything from a form's start tag to its end tag).</summary>
    private static string AdminFormBlocks(string html) =>
        string.Concat(
            Regex
                .Matches(html, "<form\b[^>]*>.*?</form>", RegexOptions.Singleline)
                .Select(m => m.Value)
                .Where(v => PostForm().Match(v).Value.Contains("action=\"/admin", StringComparison.Ordinal) && PostForm().IsMatch(v))
        );

    [Fact]
    public async Task A_read_only_manager_gets_no_working_change_controls_on_any_staff_page()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var mgr = await ManagerAsync(f);

        foreach (var url in StaffPages)
        {
            var html = await PageAsync(mgr, url);
            // Every POST form that is left holds its fields disabled and no submit button.
            Assert.All(Forms(html), form => Assert.Contains("data-readonly=\"true\"", form));
            Assert.DoesNotContain("type=\"submit\"", AdminFormBlocks(html), StringComparison.Ordinal);
            Assert.Empty(OwnerOnlyLink().Matches(html));
        }

        // The owner sees working forms on the same pages.
        var ownerHtml = await PageAsync(owner, "/admin/gift-codes");
        Assert.NotEmpty(Forms(ownerHtml));
        Assert.DoesNotContain("data-readonly", ownerHtml);
    }

    [Fact]
    public async Task A_read_only_manager_still_reads_the_values_in_a_settings_form()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var mgr = await ManagerAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AdminListPageSize = 37 });

        var html = await PageAsync(mgr, "/admin/settings");
        Assert.Contains("<fieldset disabled class=\"k-readonly\">", html);
        Assert.Matches("<input[^>]*name=\"AdminListPageSize\"[^>]*value=\"37\"", html);
        Assert.Contains("data-admin-readonly", html);
    }

    [Fact]
    public async Task A_manager_who_may_change_things_gets_the_forms_but_never_the_owner_only_ones()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var mgr = await ManagerAsync(f);
        await SetCanChangeAsync(f, true);

        var codes = await PageAsync(mgr, "/admin/gift-codes");
        Assert.Contains("action=\"/admin/gift-codes/codes\"", codes);
        // The page's own forms are live; the only read-only form is the owner-only giftcodes settings group (S2-2).
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(codes, "data-readonly"));
        Assert.Contains("data-settings-group=\"giftcodes\" data-readonly=\"true\"", codes);

        // Pure owner-only actions are gone; owner-only settings forms are shown disabled, never submittable.
        var controls = await PageAsync(mgr, "/admin/controls");
        Assert.DoesNotContain("/admin/cache/clear", controls);
        Assert.DoesNotContain("/admin/test-connection", controls);
        Assert.DoesNotContain("/admin/cached-only", controls);
        Assert.DoesNotContain("/admin/backup", controls);
        Assert.DoesNotContain("Database backup", controls);

        var settings = await PageAsync(mgr, "/admin/settings");
        Assert.All(Forms(settings), form => Assert.Contains("data-readonly=\"true\"", form));
        Assert.DoesNotContain("type=\"submit\"", AdminFormBlocks(settings));

        foreach (
            var url in new[]
            {
                "/admin/usage",
                "/admin/crawler",
                "/admin/data",
                "/admin/history",
                "/admin/bear-hunt",
                "/admin/gift-redeem",
                "/admin/gift-redeem/proxies",
                "/admin/gift-redeem/exits",
                "/admin/gift-redeem/limits",
                "/admin",
            }
        )
        {
            var html = await PageAsync(mgr, url);
            Assert.Empty(OwnerOnlyLink().Matches(html));
            foreach (
                var action in new[]
                {
                    "/admin/usage/settings",
                    "/admin/crawler/reseed",
                    "/admin/crawler/clear",
                    "/admin/data/delete-all",
                    "/admin/data/images-clear",
                    "/admin/history/settings",
                    "/admin/bear-hunt/settings",
                    "/admin/gift-redeem/proxies/clear",
                }
            )
                Assert.DoesNotMatch($"<form\\b[^>]*action=\"{Regex.Escape(action)}\"(?![^>]*data-readonly)", html);
        }

        Assert.DoesNotContain("href=\"/admin/keys\"", await PageAsync(mgr, "/admin/status"));
    }

    [Fact]
    public async Task The_owner_sees_every_form_and_link()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f); // the break-glass owner, who has no site account

        async Task<string> PageAsync(AdminSession s, string url) => await (await s.GetAsync(url)).Content.ReadAsStringAsync();
        var controls = await PageAsync(owner, "/admin/controls");
        foreach (var action in new[] { "/admin/cache/clear", "/admin/test-connection", "/admin/cached-only", "/admin/backup" })
            Assert.Contains(action, controls);

        var settings = await PageAsync(owner, "/admin/settings");
        Assert.Matches("<form\\b[^>]*action=\"/admin/settings\"(?![^>]*data-readonly)", settings);
        Assert.Contains("type=\"submit\"", settings);
        Assert.Contains("href=\"/admin/keys\"", await PageAsync(owner, "/admin/status"));
        Assert.DoesNotContain("data-readonly", await PageAsync(owner, "/admin/crawler"));
    }

    [Fact]
    public async Task The_admin_menus_have_neutral_names_for_a_manager()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var html = await PageAsync(await ManagerAsync(f), "/admin");
        Assert.Contains("aria-label=\"Admin sections\"", html);
        Assert.Contains("aria-label=\"Admin menu\"", html);
        Assert.DoesNotContain("Owner sections", html);
    }

    [Fact]
    public async Task Event_types_with_none_show_the_empty_state()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>().ExecuteAsync("DELETE FROM event_types");

        var html = await PageAsync(owner, "/admin/event-types");
        Assert.Contains("data-types-empty", html);
        Assert.DoesNotContain("<thead>", html);
    }

    [Fact]
    public async Task The_proxy_list_is_paged_and_each_row_keeps_its_remove_form()
    {
        using var env = new RedeemEnv();
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AdminListPageSize = 5 });
        var owner = await OwnerAsync(env.Site);
        var lines = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"http://198.51.100.{i}:3128"));
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = lines, ["type"] = "http" }
        );
        await env.Get<RedeemProxyTasks>().Completion;

        async Task<string> Page(string query) => await PageAsync(owner, "/admin/gift-redeem/proxies" + query);
        int Rows(string html) => Regex.Matches(html, "<tr [^>]*data-proxy=\"").Count;
        int Removes(string html) => Regex.Matches(html, "action=\"/admin/gift-redeem/proxies/[0-9a-f]+/remove\"").Count;

        var first = await Page("");
        Assert.Equal(5, Rows(first));
        Assert.Equal(5, Removes(first));
        Assert.Contains("data-proxies-stored=\"12\"", first);
        Assert.Contains("data-pager=\"xp\"", first);
        Assert.Contains("xp=2", first);

        var third = await Page("?xp=3");
        Assert.Equal(2, Rows(third));
        Assert.Equal(2, Removes(third));
        Assert.Matches("<details id=\"proxies-list\" class=\"k-fold\" open", third); // a later page opens the fold

        Assert.Equal(2, Rows(await Page("?xp=99"))); // a stale page clamps to the last one
        Assert.Equal(4, Rows(await Page("?xq=198.51.100.1&xp=1"))); // .1, .10, .11 and .12
    }

    [Fact]
    public async Task A_read_only_manager_still_sees_each_signups_recorded_attendance()
    {
        // The attendance buttons are also the only display of the saved value (the pressed one), so the form stays, disabled.
        using var env = new EventsEnv(testSignIn: true);
        env.KnowPlayer("123456789", name: "Ann", power: 55_000_000);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var ev = await env.EventAsync();
        await env.Signups.AddByOwnerAsync(ev, await env.TypeAsync(), new SignupInput("123456789", null, null, null, null, null));
        var signup = (await env.Signups.ListAsync(ev.Id)).Single();
        var url = $"/admin/events/{ev.Id}";
        await owner.PostFormAsync(url, $"{url}/signups/{signup.Id}/attendance", new() { ["attendance"] = "joined" });

        var mgr = await ManagerAsync(env.Site);
        var html = await PageAsync(mgr, url);
        var form = Regex.Match(html, $"<form[^>]*action=\"{url}/signups/{signup.Id}/attendance\"[^>]*>.*?</form>", RegexOptions.Singleline);
        Assert.True(form.Success);
        Assert.Contains("data-readonly=\"true\"", form.Value);
        Assert.Contains("<fieldset disabled class=\"k-readonly\">", form.Value);
        Assert.Matches("aria-pressed=\"true\"[^>]*>[^<]*", form.Value);
        Assert.DoesNotContain("k-readonly-show", html);
    }
}