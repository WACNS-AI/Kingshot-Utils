using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Me;

/// <summary>The pages of S1-2: the locale endpoint, the saved language on a new device, the account page's ladder and hint, and the admin form.</summary>
public sealed class MeWebTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    [Fact]
    public async Task Locale_endpoint_saves_a_zone_keeps_it_on_ifEmpty_and_refuses_a_bad_one()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "me1", "me1@example.com", true, "Me One"));
        var locales = f.Services.GetRequiredService<UserLocaleStore>();

        var res = await s.PostFormAsync("/account", "/me/locale", new() { ["timeZone"] = "Africa/Cairo", ["ifEmpty"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/account?r=locale#acct-locale", res.Headers.Location!.OriginalString);
        Assert.Equal("Africa/Cairo", (await locales.GetAsync(s.UserId!.Value))!.TimeZoneId);

        await s.PostFormAsync("/account", "/me/locale", new() { ["timeZone"] = "Asia/Tokyo", ["ifEmpty"] = "true" });
        Assert.Equal("Africa/Cairo", (await locales.GetAsync(s.UserId!.Value))!.TimeZoneId);

        await s.PostFormAsync("/account", "/me/locale", new() { ["timeZone"] = "Asia/Tokyo" });
        Assert.Equal("Asia/Tokyo", (await locales.GetAsync(s.UserId!.Value))!.TimeZoneId);

        var bad = await s.PostFormAsync("/account", "/me/locale", new() { ["timeZone"] = "Mars/Olympus" });
        Assert.Equal("/account?r=timezone#acct-locale", bad.Headers.Location!.OriginalString);
        Assert.Equal("Asia/Tokyo", (await locales.GetAsync(s.UserId!.Value))!.TimeZoneId);
        Assert.Contains("That time zone is not valid", await BodyAsync(await s.GetAsync("/account?r=timezone")));
    }

    [Fact]
    public async Task Anonymous_pages_carry_no_me_script()
    {
        using var f = NewFactory();
        using var anon = f.CreateClient();
        var html = await BodyAsync(await anon.GetAsync("/signin"));
        Assert.DoesNotContain("/js/k/me", html);
        Assert.DoesNotContain("data-me-tz-form", html);
    }

    [Fact]
    public async Task Locale_endpoint_needs_a_sign_in_and_an_antiforgery_token()
    {
        using var f = NewFactory();
        using var anon = f.CreateClient(new() { AllowAutoRedirect = false });
        var res = await anon.PostAsync("/me/locale", new FormUrlEncodedContent(new Dictionary<string, string> { ["timeZone"] = "UTC" }));
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);

        var s = await UserSession.SignedInAsync(f, Id("Google", "me2", "me2@example.com", true, "Me Two"));
        var noToken = await s.PostAsync("/me/locale", new() { ["timeZone"] = "UTC" });
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
    }

    [Fact]
    public async Task A_language_change_while_signed_in_is_saved_and_a_new_device_gets_it()
    {
        using var f = NewFactory();
        var id = Id("Google", "me3", "me3@example.com", true, "Me Three");
        var first = await UserSession.SignedInAsync(f, id);
        await first.PostFormAsync("/account", "/language/set", new() { ["culture"] = "ar", ["returnUrl"] = "/account" });
        Assert.Equal("ar", (await f.Services.GetRequiredService<UserLocaleStore>().GetAsync(first.UserId!.Value))!.Culture);

        // A second device: same account, no language cookie.
        var second = await UserSession.SignedInAsync(f, id);
        Assert.False(second.HasCookie(".AspNetCore.Culture"));
        var res = await second.GetAsync("/account", "text/html");
        var html = await BodyAsync(res);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.True(second.HasCookie(".AspNetCore.Culture"));
    }

    [Fact]
    public async Task A_read_only_view_as_language_switch_sets_the_cookie_but_never_saves_to_the_viewed_account()
    {
        using var f = Kingshot_Utils.Tests.ViewAs.ViewAsHarness.NewFactory();
        var owner = await Kingshot_Utils.Tests.ViewAs.ViewAsHarness.OwnerAsync(f);
        var target = await Kingshot_Utils.Tests.ViewAs.ViewAsHarness.AddUserAsync(f, "me-viewas", "Viewed Person");
        await Kingshot_Utils.Tests.ViewAs.ViewAsHarness.StartOkAsync(owner, target);

        var res = await owner.PostFormAsync("/account", "/language/set", new() { ["culture"] = "ar", ["returnUrl"] = "/account" });
        Assert.NotEqual(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.True(owner.HasCookie(".AspNetCore.Culture"));
        Assert.Null(await f.Services.GetRequiredService<UserLocaleStore>().GetAsync(target));

        // A read-only view posts nothing for the viewed account: no time zone form or script on the page.
        var page = await BodyAsync(await owner.GetAsync("/account"));
        Assert.DoesNotContain("data-me-tz-form", page);
        Assert.DoesNotContain("me-tz.js", page);
    }

    [Fact]
    public async Task Account_page_shows_the_ladder_the_hint_banner_and_the_zone_form()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "me4", "me4@example.com", true, "Me Four"));
        var html = await BodyAsync(await s.GetAsync("/account"));

        Assert.Contains("data-ladder=\"unlinked\"", html);
        Assert.Contains("What your account unlocks", html);
        Assert.Contains("1. Link your player", html);
        Assert.Contains("data-me-field=\"governorId\"", html);
        Assert.Contains("data-me-hint-banner", html);
        Assert.Contains("data-account-locale", html);
        Assert.Contains("data-me-config", html);
        Assert.Contains("data-hint=\"on\"", html);
        Assert.Contains("data-me-tz-form", html);
        Assert.Contains("/js/k/me.js", html);
        Assert.Contains("/js/k/me-tz.js", html);

        // Arabic exists for every key the ladder uses.
        await s.PostFormAsync("/account", "/language/set", new() { ["culture"] = "ar", ["returnUrl"] = "/account" });
        var ar = await BodyAsync(await s.GetAsync("/account"));
        Assert.Contains("ما الذي يفتحه حسابك", ar);
        Assert.Contains("اربط لاعبك", ar);
        Assert.DoesNotContain("What your account unlocks", ar);
    }

    [Fact]
    public async Task Ladder_follows_the_state_linked_then_verified()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "me5", "me5@example.com", true, "Me Five"));
        var userId = s.UserId!.Value;
        var links = f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.GovernorLinkStore>();
        var gid = "930000005";
        try
        {
            await links.LinkAsync(userId, gid);
            var linked = await BodyAsync(await s.GetAsync("/account"));
            Assert.Contains("data-ladder=\"linked\"", linked);
            Assert.Contains("data-ladder-verify", linked);

            await f.Services.GetRequiredService<IGovernorVerification>().GrantAsync(userId, gid, VerificationMethods.RenameCode);
            var verified = await BodyAsync(await s.GetAsync("/account"));
            Assert.Contains("data-ladder=\"verified\"", verified);
            Assert.Contains("Verified by a rename code", verified);
            Assert.Contains("Role not known yet", verified);
            Assert.DoesNotContain("data-me-hint-banner", verified); // linked: no "save it" banner
        }
        finally
        {
            await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM users WHERE id = @userId", new { userId });
        }
    }

    [Fact]
    public async Task Hint_off_turns_the_script_config_and_the_banner_off()
    {
        using var f = NewFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var s = await UserSession.SignedInAsync(f, Id("Google", "me6", "me6@example.com", true, "Me Six"));
        var original = await settings.GetAsync();
        try
        {
            await settings.SaveAsync(original with { MeDeviceHintEnabled = false });
            var html = await BodyAsync(await s.GetAsync("/account"));
            Assert.Contains("data-hint=\"off\"", html);
            Assert.DoesNotContain("data-me-hint-banner", html);
            Assert.DoesNotContain("data-me-hint-forget", html);
        }
        finally
        {
            await settings.SaveAsync(original);
        }
    }

    [Fact]
    public async Task Admin_form_saves_the_me_settings_and_refuses_bad_values()
    {
        using var f = NewFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Contains("data-me-settings", html);
        Assert.Contains("name=\"MeOfficerMethods\"", html);

        var good = new List<KeyValuePair<string, string>>
        {
            new("MeOfficerMinRank", "5"),
            new("MeOfficerMethods", "claim"),
            new("MeOfficerMethods", "screenshot"),
            new("MeRankMap", "9=R5"),
            new("MeStaleHours", "24"),
            new("MeCacheSeconds", "30"),
            new("MeDefaultTimeZone", "Africa/Cairo"),
            new("MeDeviceHintEnabled", "true"),
        };
        var original = await settings.GetAsync();
        try
        {
            var res = await owner.PostFormPairsAsync("/admin/users", "/admin/users/me-settings", good);
            Assert.Equal("/admin/users?done=me-saved", res.Headers.Location!.OriginalString);
            var saved = await settings.GetAsync();
            Assert.Equal(5, saved.MeOfficerMinRank);
            Assert.Equal("claim,screenshot", saved.MeOfficerMethods);
            Assert.Equal("9=R5", saved.MeRankMap);
            Assert.Equal(24, saved.MeStaleHours);
            Assert.Equal(30, saved.MeCacheSeconds);
            Assert.Equal("Africa/Cairo", saved.MeDefaultTimeZone);
            Assert.True(saved.MeDeviceHintEnabled);
            Assert.False(saved.MeSweepEnabled); // unticked

            foreach (var (field, value) in new[] { ("MeOfficerMinRank", "6"), ("MeStaleHours", "0"), ("MeCacheSeconds", "601"), ("MeDefaultTimeZone", "Nowhere/Land"), ("MeRankMap", "nonsense"), ("MeOfficerMethods", "telepathy") })
            {
                var bad = good.Where(p => p.Key != field).Append(new(field, value)).ToList();
                var refused = await owner.PostFormPairsAsync("/admin/users", "/admin/users/me-settings", bad);
                Assert.Equal("/admin/users?error=me-range", refused.Headers.Location!.OriginalString);
            }
            Assert.Equal(5, (await settings.GetAsync()).MeOfficerMinRank);
            Assert.Contains("Me settings saved.", await BodyAsync(await owner.GetAsync("/admin/users?done=me-saved")));
        }
        finally
        {
            await settings.SaveAsync(original);
        }
    }

    [Fact]
    public void Defaults_match_the_spec()
    {
        var s = new SiteSettings();
        Assert.Equal(4, s.MeOfficerMinRank);
        Assert.Equal("claim,rename-code,owner", s.MeOfficerMethods);
        Assert.Equal("", s.MeRankMap);
        Assert.Equal(72, s.MeStaleHours);
        Assert.Equal(60, s.MeCacheSeconds);
        Assert.Equal("UTC", s.MeDefaultTimeZone);
        Assert.True(s.MeDeviceHintEnabled);
        Assert.True(s.MeSweepEnabled);
    }
}
