using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class AllSettingsPageTests
{
    private static SiteFactory Site() =>
        // At its default, nav.plans_page_enabled writes no settings row, so an untouched page shows no reset.
        new SiteFactory().WithPlansPageAtDefault().ConfigureTestServices(s =>
        {
            s.AddSingleton(
                new SettingDef(
                    "allpage.limit",
                    SettingType.Int,
                    10,
                    "allpage",
                    "Settings.Group.Save",
                    "Settings.Group.Saved",
                    Min: 1,
                    Max: 50
                )
            );
            s.AddSingleton(
                new SettingDef(
                    "other.mode",
                    SettingType.Enum,
                    "a",
                    "other",
                    "Settings.Field.Modified",
                    "Settings.Field.SecretSet",
                    Allowed: ["a", "b"]
                )
            );
        });

    [Fact]
    public async Task The_page_needs_a_sign_in()
    {
        using var f = Site();
        var anonymous = await new AdminSession(f).GetAsync("/admin/settings/all");
        Assert.NotEqual(HttpStatusCode.OK, anonymous.StatusCode);
    }

    [Fact]
    public async Task The_owner_sees_every_group_with_keys_defaults_and_no_reset_for_an_untouched_setting()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var html = await (await admin.GetAsync("/admin/settings/all")).Content.ReadAsStringAsync();
        Assert.Contains("allpage.limit", html);
        Assert.Contains("other.mode", html);
        Assert.Contains("Default: 10.", html);
        Assert.DoesNotContain("/reset/", html);
    }

    [Fact]
    public async Task Search_matches_key_label_and_help_and_says_so_when_nothing_matches()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var byKey = await (await admin.GetAsync("/admin/settings/all?q=allpage")).Content.ReadAsStringAsync();
        Assert.Contains("allpage.limit", byKey);
        Assert.DoesNotContain("other.mode", byKey);

        var byHelp = await (await admin.GetAsync("/admin/settings/all?q=leave+blank+to+keep")).Content.ReadAsStringAsync();
        Assert.Contains("other.mode", byHelp);
        Assert.DoesNotContain("allpage.limit", byHelp);

        var none = await (await admin.GetAsync("/admin/settings/all?q=zzzz")).Content.ReadAsStringAsync();
        Assert.Contains("No setting matches &#x27;zzzz&#x27;.", none);
    }

    [Fact]
    public async Task A_changed_setting_shows_a_reset_and_the_changed_only_filter_keeps_just_it()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("allpage.limit", "25", "tester");

        var html = await (await admin.GetAsync("/admin/settings/all?modified=true")).Content.ReadAsStringAsync();
        Assert.Contains("allpage.limit", html);
        Assert.DoesNotContain("other.mode", html);
        Assert.Contains("/admin/settings/group/allpage/reset/allpage.limit", html);
        Assert.Contains("tester", html);
    }

    [Fact]
    public async Task Save_is_the_first_submit_button_of_the_group_form_and_reset_posts_from_its_own_form()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("allpage.limit", "25", "tester");

        var html = await (await admin.GetAsync("/admin/settings/all")).Content.ReadAsStringAsync();
        var start = html.IndexOf("data-settings-group=\"allpage\"", StringComparison.Ordinal);
        var end = html.IndexOf("</form>", start, StringComparison.Ordinal);
        var form = html[start..end];
        // Enter in a field presses the first submit button that belongs to this form: it must be Save (a reset button points at its own form).
        var own = System.Text.RegularExpressions.Regex.Matches(form, @"<button(?![^>]*\sform=)[^>]*>");
        Assert.Equal("<button type=\"submit\" class=\"k-btn k-btn--filled\">", own[0].Value);
        Assert.Contains("form=\"reset-setting-allpage-limit\"", form);
        Assert.DoesNotContain("formaction", html);
        Assert.Contains(
            "<form id=\"reset-setting-allpage-limit\" method=\"post\" action=\"/admin/settings/group/allpage/reset/allpage.limit\">",
            html
        );
    }

    [Fact]
    public async Task Reset_puts_the_default_back_and_an_unknown_key_is_not_found()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISettings>();
        await settings.SetAsync("allpage.limit", "25", "tester");

        var response = await admin.PostFormAsync(
            "/admin/settings/all",
            "/admin/settings/group/allpage/reset/allpage.limit",
            new() { ["returnUrl"] = "/admin/settings/all?q=allpage" }
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/settings/all?q=allpage", response.Headers.Location!.OriginalString);
        Assert.Equal(10, await settings.GetAsync(new SettingKey<int>("allpage.limit")));

        var missing = await admin.PostFormAsync("/admin/settings/all", "/admin/settings/group/allpage/reset/other.mode", new());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
