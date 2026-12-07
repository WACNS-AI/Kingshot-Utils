using System.Net;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class SettingsGroupFormTests
{
    private static SiteFactory Site() =>
        new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton(new SettingDef("formtest.limit", SettingType.Int, 10, "formtest", "Settings.Group.Save", "Settings.Group.Saved", Min: 1, Max: 50));
            s.AddSingleton(new SettingDef("formtest.mode", SettingType.Enum, "a", "formtest", "Settings.Group.Save", "Settings.Group.Saved", Allowed: ["a", "b"]));
        });

    [Fact]
    public async Task The_group_endpoint_needs_the_owner()
    {
        using var f = Site();
        var anonymous = await new AdminSession(f).GetAsync("/admin/settings/group/formtest");
        Assert.NotEqual(HttpStatusCode.OK, anonymous.StatusCode);
    }

    [Fact]
    public async Task A_valid_post_saves_every_field_and_goes_back_to_the_page()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var response = await admin.PostFormAsync(
            "/admin/blocking",
            "/admin/settings/group/formtest",
            new()
            {
                ["setting:formtest.limit"] = "25",
                ["setting:formtest.mode"] = "b",
                ["returnUrl"] = "/admin/blocking",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/blocking", response.Headers.Location!.OriginalString);
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.Equal(25, await settings.GetAsync(new SettingKey<int>("formtest.limit")));
        Assert.Equal("b", await settings.GetAsync(new SettingKey<string>("formtest.mode")));
    }

    [Fact]
    public async Task One_bad_field_saves_nothing_and_a_foreign_return_url_is_ignored()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var response = await admin.PostFormAsync(
            "/admin/blocking",
            "/admin/settings/group/formtest",
            new()
            {
                ["setting:formtest.limit"] = "999",
                ["setting:formtest.mode"] = "b",
                ["returnUrl"] = "https://evil.example/x",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/admin/settings", response.Headers.Location!.OriginalString);
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.Equal(10, await settings.GetAsync(new SettingKey<int>("formtest.limit")));
        Assert.Equal("a", await settings.GetAsync(new SettingKey<string>("formtest.mode")));
    }

    [Fact]
    public async Task An_unknown_group_is_not_found()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var response = await admin.PostFormAsync("/admin/blocking", "/admin/settings/group/nothing", new() { ["returnUrl"] = "/admin/blocking" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
