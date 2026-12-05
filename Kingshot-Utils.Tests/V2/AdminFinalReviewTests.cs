using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Final-review fixes of the owner pages: the banned-account traffic link, the themes inputs, the accent error, notice tones and the phone status.</summary>
public class AdminFinalReviewTests
{
    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", .. parts])).Replace("\r\n", "\n");

    [Fact]
    public async Task A_banned_accounts_requests_link_filters_traffic_by_that_user()
    {
        using var f = new SiteFactory();
        var outcome = await f
            .Services.GetRequiredService<AccountService>()
            .SignInExternalAsync(new ExternalIdentity("Google", "banned-g", "Banned Bo", "bo@example.test", true, null));
        var id = ((SignInOutcome.Created)outcome).User.Id;
        var owner = await AdminSession.SignedInAsync(f);
        await owner.PostFormAsync("/admin/users", $"/admin/users/{id}/ban", new() { ["banned"] = "true" });

        var html = await (await owner.GetAsync("/admin/blocking")).Content.ReadAsStringAsync();

        Assert.Contains($"href=\"/admin/traffic?range=30d&amp;user={id}\"", html);
        Assert.DoesNotContain("&amp;amp;", html);
        Assert.DoesNotContain("amp;user=", html.Replace($"&amp;user={id}", ""));
    }

    [Fact]
    public async Task The_themes_inputs_take_their_limits_from_the_settings_constants()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        void Range(string name, int min, int max) =>
            Assert.Matches($"<input id=\"{name}\"[^>]*min=\"{min}\" max=\"{max}\"", html);
        Range("GiftMoodHours", SiteSettings.MinGiftMoodHours, SiteSettings.MaxGiftMoodHours);
        Range("MoodCacheSeconds", SiteSettings.MinMoodCacheSeconds, SiteSettings.MaxMoodCacheSeconds);
        Range("ShareCardCacheMb", SiteSettings.MinShareCardCacheMb, SiteSettings.MaxShareCardCacheMb);
        Range("ShareCardMaxAgeHours", SiteSettings.MinShareCardMaxAgeHours, SiteSettings.MaxShareCardMaxAgeHours);
        Range("ShareCardRenderSlots", SiteSettings.MinShareCardRenderSlots, SiteSettings.MaxShareCardRenderSlots);
        // Ten stages of the longest length, each with a comma and a space, fit: the browser must not cut a list the server takes.
        var length = SiteSettings.MaxKvkBattleStages * (SiteSettings.MaxKvkBattleStageLength + 2);
        Assert.Equal(length, SiteSettings.MaxKvkBattleStagesText);
        Assert.True(length >= 10 * 40 + 9 * 2);
        Assert.Matches($"<input id=\"KvkBattleStages\"[^>]*maxlength=\"{length}\"", html);
    }

    [Fact]
    public void The_stage_name_limit_is_one_constant_used_by_the_controller()
    {
        var controller = Source("Features", "AdminSite", "Controllers", "AdminController.cs");
        Assert.Contains("x.Length > SiteSettings.MaxKvkBattleStageLength", controller);
        Assert.DoesNotContain("x.Length > 40", controller);
    }

    [Fact]
    public async Task An_invalid_hue_is_reported_once_by_the_field()
    {
        await using var site = await SeededSite.CreateAsync();
        const string url = "/admin/alliances/1241/NAM/accent";
        await site.Factory.Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO search_alliances (kid, tag, name, updated_utc) VALUES (@kid, @tag, 'Test alliance', UTC_TIMESTAMP(6)) ON DUPLICATE KEY UPDATE updated_utc = VALUES(updated_utc)",
                new { kid = 1241, tag = "NAM" },
                CancellationToken.None
            );
        var owner = await site.OwnerAsync();

        var res = await owner.PostFormAsync(url, url, new() { ["hue"] = "360" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Single(Regex.Matches(html, "k-field-error"));
        Assert.DoesNotContain("k-notice", html.Substring(html.IndexOf("k-ad-panes", StringComparison.Ordinal), Math.Min(400, html.Length - html.IndexOf("k-ad-panes", StringComparison.Ordinal))));
    }

    [Fact]
    public void Login_and_claim_show_the_not_configured_notice_in_the_same_tone()
    {
        string Tone(string view) =>
            Regex.Match(Source("Features", "AdminSite", "Views", "Admin", view), "KNoticeVm\\(\"(\\w+)\", L\\[\"Admin.NotConfigured\"\\]").Groups[1].Value;

        Assert.NotEmpty(Tone("Login.cshtml"));
        Assert.Equal(Tone("Login.cshtml"), Tone("Claim.cshtml"));
    }

    [Fact]
    public async Task The_phone_menu_sheet_carries_the_head_status_the_phone_hides()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/__probe/x?status=1")).Content.ReadAsStringAsync();

        var sheet = html.Substring(html.IndexOf("<dialog class=\"k-sheet\" id=\"admin-menu\"", StringComparison.Ordinal));
        sheet = sheet[..sheet.IndexOf("</dialog>", StringComparison.Ordinal)];
        Assert.Contains("data-admin-sheet-status=\"ok\"", sheet);
        Assert.Contains("All good", sheet);
        // The head chip stays the one live region.
        Assert.Single(Regex.Matches(html, "data-admin-status="));
        Assert.Single(Regex.Matches(html, "role=\"status\" *>All good"));
        // No status, nothing extra in the sheet.
        var plain = await (await owner.GetAsync("/admin/__probe/x")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-admin-sheet-status", plain);
    }

    [Fact]
    public void The_sheet_status_is_hidden_where_the_head_chip_shows()
    {
        var css = Source("wwwroot", "css", "v2", "admin", "10-shell.css");
        Assert.Matches(@"@media \(min-width: 48rem\) \{\s*\.k-adm-sheet-status \{\s*display: none;", css);
    }
}
