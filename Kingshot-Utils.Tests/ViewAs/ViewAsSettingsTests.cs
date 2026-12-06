using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>The view-as switches and numbers: defaults, the admin form, and its limits.</summary>
public class ViewAsSettingsTests
{
    private const string Token = "__RequestVerificationToken";

    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    [Fact]
    public void Defaults_are_on_off_15_on_and_20()
    {
        var s = new SiteSettings();
        Assert.True(s.ViewAsEnabled);
        Assert.False(s.ViewAsFullAccessEnabled);
        Assert.Equal(15, s.ViewAsMinutes);
        Assert.True(s.ViewAsNotifyUser);
        Assert.Equal(20, s.ViewAsMaxStartsPerHour);
        Assert.Equal((5, 120), (SiteSettings.MinViewAsMinutes, SiteSettings.MaxViewAsMinutes));
    }

    [Fact]
    public async Task The_admin_form_keeps_its_fields_and_saves_what_is_posted()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/users")).Content.ReadAsStringAsync();
        var form = RenderedForm.One(html, "/admin/users/view-as-settings");
        Assert.Equal(["ViewAsEnabled", "ViewAsFullAccessEnabled", "ViewAsMaxStartsPerHour", "ViewAsMinutes", "ViewAsNotifyUser", Token], form.Names);
        Assert.Equal("15", form.ValueOf("ViewAsMinutes"));
        Assert.Equal("true", form.ValueOf("ViewAsEnabled"));
        Assert.Null(form.ValueOf("ViewAsFullAccessEnabled")); // off by default

        var res = await form.SubmitAsync(
            owner,
            "/admin/users",
            new Dictionary<string, string?>
            {
                ["ViewAsFullAccessEnabled"] = "true",
                ["ViewAsNotifyUser"] = null, // unticked
                ["ViewAsMinutes"] = "45",
                ["ViewAsMaxStartsPerHour"] = "7",
            }
        );
        Assert.Equal("/admin/users?done=viewas-saved", Loc(res));
        var saved = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.True(saved.ViewAsEnabled);
        Assert.True(saved.ViewAsFullAccessEnabled);
        Assert.False(saved.ViewAsNotifyUser);
        Assert.Equal(45, saved.ViewAsMinutes);
        Assert.Equal(7, saved.ViewAsMaxStartsPerHour);
        Assert.Contains("View-as settings saved.", await (await owner.GetAsync("/admin/users?done=viewas-saved")).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("4", "20")]
    [InlineData("121", "20")]
    [InlineData("15", "0")]
    [InlineData("15", "201")]
    [InlineData("", "20")]
    public async Task Values_outside_their_range_are_refused_and_nothing_is_saved(string minutes, string starts)
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/users")).Content.ReadAsStringAsync();
        var res = await RenderedForm
            .One(html, "/admin/users/view-as-settings")
            .SubmitAsync(owner, "/admin/users", new Dictionary<string, string?> { ["ViewAsMinutes"] = minutes, ["ViewAsMaxStartsPerHour"] = starts, ["ViewAsEnabled"] = null });
        Assert.Equal("/admin/users?error=viewas-range", Loc(res));
        var kept = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.True(kept.ViewAsEnabled);
        Assert.Equal(15, kept.ViewAsMinutes);
    }

    [Fact]
    public async Task The_minutes_setting_sets_the_session_length()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        await SaveSettingsAsync(f, s => s with { ViewAsMinutes = 60 });
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        Assert.Matches("ends in (59|60) min", await PageAsync(owner, "/"));
    }

    [Fact]
    public async Task Only_the_owner_can_save_the_settings()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var plain = await Kingshot_Utils.Tests.Infrastructure.UserSession.SignedInAsync(f, Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "plain", name: "Plain Pat"));
        var res = await plain.PostFormAsync("/account", "/admin/users/view-as-settings", new() { ["ViewAsEnabled"] = "true", ["ViewAsMinutes"] = "99", ["ViewAsMaxStartsPerHour"] = "5" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(15, (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).ViewAsMinutes);
    }
}
