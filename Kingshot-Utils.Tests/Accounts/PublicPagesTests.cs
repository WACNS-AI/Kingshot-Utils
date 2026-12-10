using Kingshot_Utils.Features.Plans;
using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

public class PublicPagesTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<string> GetAsync(HttpClient client, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Plans_page_lists_enabled_plans_with_coming_soon_button()
    {
        using var f = NewFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.SaveAsync(new Plan(0, "secret", "Hidden Plan", "$99", 1, 9, 50, false, false));
        var html = await GetAsync(f.CreateClient(), "/plans");

        Assert.Contains("data-plan=\"free\"", html);
        Assert.Contains("data-plan=\"supporter\"", html);
        Assert.DoesNotContain("Hidden Plan", html);
        Assert.Contains("$2 / month", html);
        // Wait and hourly allowance.
        Assert.Contains("30 min", html);
        Assert.Contains("20 per hour", html);
        Assert.Contains("5 min", html);
        Assert.Contains("100 per hour", html);

        var supporter = html[html.IndexOf("data-plan=\"supporter\"", StringComparison.Ordinal)..];
        Assert.Contains("data-plan-soon", supporter);
        Assert.Contains("Coming soon", supporter);
        Assert.Contains("disabled", supporter[..supporter.IndexOf("</li>", StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task Plans_page_follows_edits_and_marks_the_signed_in_visitors_plan()
    {
        using var f = NewFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "g1"));
        await plans.AssignAsync(s.UserId!.Value, (await plans.ListAsync())[1].Id, null, null, null);
        await plans.SaveAsync((await plans.ListAsync())[1] with { RefreshesPerHour = 250 });

        var html = await (await s.GetAsync("/plans")).Content.ReadAsStringAsync();
        Assert.Contains("250 per hour", html);
        var supporter = html[html.IndexOf("data-plan=\"supporter\"", StringComparison.Ordinal)..];
        Assert.Contains("data-plan-current", supporter[..supporter.IndexOf("</li>", StringComparison.Ordinal)]);
        Assert.DoesNotContain("data-plan-current", await GetAsync(f.CreateClient(), "/plans"));
    }

    [Theory]
    [InlineData("/plans")]
    [InlineData("/privacy")]
    [InlineData("/privacy/delete-data")]
    public async Task Public_pages_are_reachable_anonymously_even_when_the_site_is_restricted(string url)
    {
        using var f = NewFactory();
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().GetAsync(url)).StatusCode);
    }

    [Theory]
    [InlineData("/privacy", "en", "What we store", "display name")]
    [InlineData("/privacy", "ar", "ما الذي نخزّنه", "اسم العرض")]
    [InlineData("/privacy/delete-data", "en", "Delete your data", "Delete my account")]
    [InlineData("/privacy/delete-data", "ar", "حذف بياناتك", "حذف حسابي")]
    [InlineData("/plans", "ar", "قريبًا", "20 في الساعة")]
    public async Task Privacy_and_delete_data_pages_render_in_en_and_ar(string url, string culture, string heading, string detail)
    {
        using var f = NewFactory();
        var html = await GetAsync(f.CreateClient(), url, culture);
        Assert.Contains($"lang=\"{culture}\"", html);
        Assert.Contains(culture == "ar" ? "dir=\"rtl\"" : "dir=\"ltr\"", html);
        Assert.Contains(heading, html);
        Assert.Contains(detail, html);
    }

    [Fact]
    public async Task Privacy_page_states_what_is_stored_and_how_to_delete()
    {
        using var f = NewFactory();
        var client = f.CreateClient();
        var privacy = await GetAsync(client, "/privacy");
        foreach (
            var term in new[]
            {
                // The "What we store" tables are generated from the privacy catalog (S8-e).
                "display name",
                "avatar link",
                "sign-in email",
                "sign-in provider",
                "Refresh history",
                "/privacy/delete-data",
            }
        )
        {
            Assert.Contains(term, privacy);
        }

        var deletion = await GetAsync(client, "/privacy/delete-data");
        Assert.Contains("data-delete-steps", deletion);
        Assert.Contains("href=\"/account\"", deletion);
        Assert.Contains("Sign in to delete my account", deletion);
    }

    [Fact]
    public async Task Footer_links_to_privacy_and_appearance_and_no_longer_to_plans()
    {
        using var f = NewFactory();
        var html = await GetAsync(f.CreateClient(), "/");
        Assert.Contains("href=\"/privacy\"", html);
        Assert.Contains("href=\"/appearance\"", html);
        // Plans left the footer and the menu (the page itself stays, reached from the account page).
        var footer = html[html.IndexOf("<footer class=\"k-footer\">", StringComparison.Ordinal)..html.IndexOf("</footer>", StringComparison.Ordinal)];
        Assert.DoesNotContain("href=\"/plans\"", footer);
    }

    [Fact]
    public async Task Account_page_shows_the_current_plan_and_its_expiry()
    {
        using var f = NewFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "g1"));

        var free = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-plan=\"free\"", free);
        Assert.Contains("Included with every account", free);

        await plans.AssignAsync(s.UserId!.Value, (await plans.ListAsync())[1].Id, DateTime.UtcNow.AddDays(10), null, null);
        var paid = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-plan=\"supporter\"", paid);
        Assert.Contains("data-account-plan-ends", paid);
        Assert.Contains("Active until", paid);
    }

    // ------------------------------------------------------------ admin plans --
    [Fact]
    public async Task Admin_plans_page_requires_owner_and_lists_seeded_plans()
    {
        using var f = NewFactory();
        var anon = await new UserSession(f).GetAsync("/admin/plans");
        Assert.Equal(HttpStatusCode.Redirect, anon.StatusCode);

        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/plans")).Content.ReadAsStringAsync();
        Assert.Contains("data-plan=\"free\"", html);
        Assert.Contains("data-plan=\"supporter\"", html);
    }

    [Fact]
    public async Task Admin_can_edit_a_plan_and_invalid_limits_are_refused_with_input_kept()
    {
        using var f = NewFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        var supporter = (await plans.ListAsync())[1];
        var owner = await AdminSession.SignedInAsync(f);

        var ok = await owner.PostFormAsync(
            "/admin/plans",
            $"/admin/plans/{supporter.Id}/save",
            new()
            {
                ["name"] = "Patron",
                ["displayPrice"] = "$3 / month",
                ["minAge"] = "10",
                ["perHour"] = "200",
                ["rateMultiplier"] = "150",
                ["rank"] = "10",
                ["enabled"] = "true",
            }
        );
        Assert.Equal("/admin/plans?done=saved", ok.Headers.Location!.ToString());
        var saved = (await plans.ListAsync())[1];
        Assert.Equal(150, saved.RateMultiplierPercent);
        Assert.Equal(
            ("Patron", "$3 / month", 10, 200),
            (saved.Name, saved.DisplayPrice, saved.RefreshMinAgeMinutes, saved.RefreshesPerHour)
        );

        var bad = await owner.PostFormAsync(
            "/admin/plans",
            $"/admin/plans/{supporter.Id}/save",
            new()
            {
                ["name"] = "Typed Name",
                ["displayPrice"] = "",
                ["minAge"] = "5000",
                ["perHour"] = "200",
                ["rateMultiplier"] = "150",
                ["rank"] = "10",
                ["enabled"] = "true",
            }
        );
        var html = await bad.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-error=\"MinAge\"", html);
        Assert.Contains("Typed Name", html);
        Assert.Matches("""\bdata-plan="supporter"[^>]*>\s*<details[^>]*\bopen="open"[^>]*>""", html);
        Assert.DoesNotMatch("""\bdata-plan="free"[^>]*>\s*<details[^>]*\bopen="open"[^>]*>""", html);
        Assert.Equal("Patron", (await plans.ListAsync())[1].Name);
    }

    [Fact]
    public async Task Admin_can_add_delete_and_move_the_default()
    {
        using var f = NewFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        var owner = await AdminSession.SignedInAsync(f);

        var add = await owner.PostFormAsync(
            "/admin/plans",
            "/admin/plans/add",
            new()
            {
                ["key"] = "gold",
                ["name"] = "Gold",
                ["displayPrice"] = "$5",
                ["minAge"] = "1",
                ["perHour"] = "500",
                ["rateMultiplier"] = "150",
                ["rank"] = "20",
                ["enabled"] = "true",
                ["isDefault"] = "true",
            }
        );
        Assert.Equal("/admin/plans?done=added", add.Headers.Location!.ToString());
        Assert.Equal(["gold"], (await plans.ListAsync()).Where(p => p.IsDefault).Select(p => p.Key));

        var free = (await plans.ListAsync()).Single(p => p.Key == "free");
        Assert.Equal(
            "/admin/plans?done=deleted",
            (await owner.PostFormAsync("/admin/plans", $"/admin/plans/{free.Id}/delete", new())).Headers.Location!.ToString()
        );
        var gold = (await plans.ListAsync()).Single(p => p.Key == "gold");
        Assert.Equal(
            "/admin/plans?error=InUse",
            (await owner.PostFormAsync("/admin/plans", $"/admin/plans/{gold.Id}/delete", new())).Headers.Location!.ToString()
        );
        Assert.Equal("gold", (await plans.DefaultAsync()).Key);
    }
}
