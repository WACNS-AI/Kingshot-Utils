using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

public class V2SettingsTests
{
    private static SiteFactory Factory()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto { Tag = "ABC" });
        return new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
    }

    private static Task<SiteSettings> Settings(SiteFactory f) => f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    private static List<KeyValuePair<string, string>> Form(
        IEnumerable<string> enabledThemes,
        string defaultTheme = "auto",
        IDictionary<string, string>? overrides = null
    )
    {
        var fields = new Dictionary<string, string>
        {
            ["HomeKingdomId"] = "42",
            ["HomeAllianceTag"] = "ABC",
            ["SiteName"] = "Test Realm",
            ["Banner"] = "",
            ["EnabledCultures"] = "en, ar",
            ["DefaultCulture"] = "ar",
            ["InteractiveDailyReserve"] = "2500",
            ["PerIpPermitsPerMinute"] = "12",
            ["AutoRefreshAgeHours"] = "24",
            ["HomeScoresRefreshMinutes"] = "5",
            ["HomeDataRefreshMinutes"] = "60",
            ["RefreshLogRetentionDays"] = "30",
            ["OverviewWindowHours"] = "24",
            ["EnabledThemesPosted"] = "true",
            ["DefaultTheme"] = defaultTheme,
        };
        foreach (var (k, v) in overrides ?? new Dictionary<string, string>())
            fields[k] = v;
        return fields.Concat(enabledThemes.Select(t => new KeyValuePair<string, string>("EnabledThemes", t))).ToList();
    }

    private static readonly string[] AllThemes = ["night", "day", "ember", "jade", "contrast"];

    [Fact]
    public void Defaults_match_spec()
    {
        var s = new SiteSettings();

        Assert.Equal("auto", s.DefaultTheme);
        Assert.Equal(AllThemes, s.EnabledThemes);
        Assert.Empty(s.KvkBattleStages);
        Assert.Equal(24, s.GiftMoodHours);
        Assert.Equal(60, s.MoodCacheSeconds);
        Assert.Equal(64, s.ShareCardCacheMb);
        Assert.Equal(24, s.ShareCardMaxAgeHours);
        Assert.Equal(2, s.ShareCardRenderSlots);
        Assert.Equal((1, 168), (SiteSettings.MinGiftMoodHours, SiteSettings.MaxGiftMoodHours));
        Assert.Equal((10, 3600), (SiteSettings.MinMoodCacheSeconds, SiteSettings.MaxMoodCacheSeconds));
        Assert.Equal((8, 1024), (SiteSettings.MinShareCardCacheMb, SiteSettings.MaxShareCardCacheMb));
        Assert.Equal((1, 720), (SiteSettings.MinShareCardMaxAgeHours, SiteSettings.MaxShareCardMaxAgeHours));
        Assert.Equal((1, 8), (SiteSettings.MinShareCardRenderSlots, SiteSettings.MaxShareCardRenderSlots));
    }

    [Fact]
    public async Task A_stored_row_without_the_new_keys_loads_the_defaults()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Old"}""" }
        );

        var s = await new SiteSettingsService(db, f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal("Old", s.SiteName);
        Assert.Equal("auto", s.DefaultTheme);
        Assert.Equal(AllThemes, s.EnabledThemes);
        Assert.Equal(24, s.GiftMoodHours);
        Assert.Equal(60, s.MoodCacheSeconds);
        Assert.Equal(64, s.ShareCardCacheMb);
        Assert.Equal(24, s.ShareCardMaxAgeHours);
    }

    [Fact]
    public async Task Values_round_trip_through_the_store()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    DefaultTheme = "jade",
                    EnabledThemes = ["night", "jade"],
                    GiftMoodHours = 48,
                    MoodCacheSeconds = 120,
                    ShareCardCacheMb = 128,
                    ShareCardMaxAgeHours = 72,
                }
            );

        var s = await new SiteSettingsService(f.Services.GetRequiredService<IMySqlDb>(), f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal("jade", s.DefaultTheme);
        Assert.Equal(["night", "jade"], s.EnabledThemes);
        Assert.Equal((48, 120, 128, 72), (s.GiftMoodHours, s.MoodCacheSeconds, s.ShareCardCacheMb, s.ShareCardMaxAgeHours));
    }

    [Fact]
    public async Task The_admin_form_saves_the_v2_settings()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync(
            "/admin/settings",
            "/admin/settings",
            Form(
                ["night", "ember", "jade"],
                "ember",
                new Dictionary<string, string> { ["GiftMoodHours"] = "48", ["MoodCacheSeconds"] = "90", ["ShareCardCacheMb"] = "100", ["ShareCardMaxAgeHours"] = "12" }
            )
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal("ember", s.DefaultTheme);
        Assert.Equal(["night", "ember", "jade"], s.EnabledThemes);
        Assert.Equal((48, 90, 100, 12), (s.GiftMoodHours, s.MoodCacheSeconds, s.ShareCardCacheMb, s.ShareCardMaxAgeHours));
    }

    [Fact]
    public async Task Battle_stage_names_are_trimmed_lower_cased_and_kept_without_repeats_and_cleared_by_an_empty_field()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync(
            "/admin/settings",
            "/admin/settings",
            Form(AllThemes, overrides: new Dictionary<string, string> { ["KvkBattleStages"] = " Showdown , war,SHOWDOWN,, " })
        );
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(["showdown", "war"], (await Settings(f)).KvkBattleStages);

        // A form without the field leaves them; an empty field clears them.
        await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", Form(AllThemes));
        Assert.Equal(["showdown", "war"], (await Settings(f)).KvkBattleStages);
        await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", Form(AllThemes, overrides: new Dictionary<string, string> { ["KvkBattleStages"] = "" }));
        Assert.Empty((await Settings(f)).KvkBattleStages);
    }

    [Fact]
    public async Task Fields_that_are_not_posted_keep_their_stored_values()
    {
        using var f = Factory();
        await f.Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { DefaultTheme = "jade", EnabledThemes = ["jade", "day"], GiftMoodHours = 5 });
        var owner = await AdminSession.SignedInAsync(f);
        var form = Form(["night"], "night");
        form.RemoveAll(p => p.Key is "EnabledThemesPosted" or "EnabledThemes" or "DefaultTheme");

        var res = await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", form);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var s = await Settings(f);
        Assert.Equal("jade", s.DefaultTheme);
        Assert.Equal(["jade", "day"], s.EnabledThemes);
        Assert.Equal(5, s.GiftMoodHours);
    }

    [Theory]
    [InlineData("GiftMoodHours", "0", "GiftMoodHoursRange")]
    [InlineData("GiftMoodHours", "169", "GiftMoodHoursRange")]
    [InlineData("MoodCacheSeconds", "9", "MoodCacheSecondsRange")]
    [InlineData("MoodCacheSeconds", "3601", "MoodCacheSecondsRange")]
    [InlineData("ShareCardCacheMb", "7", "ShareCardCacheMbRange")]
    [InlineData("ShareCardCacheMb", "1025", "ShareCardCacheMbRange")]
    [InlineData("ShareCardMaxAgeHours", "0", "ShareCardMaxAgeHoursRange")]
    [InlineData("ShareCardMaxAgeHours", "721", "ShareCardMaxAgeHoursRange")]
    [InlineData("ShareCardRenderSlots", "0", "ShareCardRenderSlotsRange")]
    [InlineData("ShareCardRenderSlots", "9", "ShareCardRenderSlotsRange")]
    public async Task Out_of_range_values_are_refused(string field, string value, string code)
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync(
            "/admin/settings",
            "/admin/settings",
            Form(AllThemes, overrides: new Dictionary<string, string> { [field] = value })
        );

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-admin-error=\"{code}\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("Kingdom Command", (await Settings(f)).SiteName);
    }

    [Theory]
    [InlineData("GiftMoodHours", "1")]
    [InlineData("GiftMoodHours", "168")]
    [InlineData("MoodCacheSeconds", "10")]
    [InlineData("MoodCacheSeconds", "3600")]
    [InlineData("ShareCardCacheMb", "8")]
    [InlineData("ShareCardCacheMb", "1024")]
    [InlineData("ShareCardMaxAgeHours", "1")]
    [InlineData("ShareCardMaxAgeHours", "720")]
    public async Task The_limits_themselves_are_accepted(string field, string value)
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync(
            "/admin/settings",
            "/admin/settings",
            Form(AllThemes, overrides: new Dictionary<string, string> { [field] = value })
        );

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
    }

    [Fact]
    public async Task Default_theme_must_be_enabled()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", Form(["night", "day"], "ember"));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"DefaultThemeNotEnabled\"", await res.Content.ReadAsStringAsync());
        Assert.Equal("auto", (await Settings(f)).DefaultTheme);
    }

    [Fact]
    public async Task Auto_is_a_valid_default_whatever_is_enabled()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", Form(["day"], "auto"));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(["day"], (await Settings(f)).EnabledThemes);
    }

    [Fact]
    public async Task At_least_one_theme_must_be_enabled()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormPairsAsync("/admin/settings", "/admin/settings", Form([]));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"EnabledThemesNone\"", await res.Content.ReadAsStringAsync());
        Assert.Equal(AllThemes, (await Settings(f)).EnabledThemes);
    }

    [Fact]
    public async Task The_settings_page_has_the_theme_and_card_fields()
    {
        using var f = Factory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        foreach (var theme in AllThemes)
            Assert.Matches($"<input(?=[^>]*name=\"EnabledThemes\")(?=[^>]*value=\"{theme}\")[^>]*checked", html);
        Assert.Contains("name=\"DefaultTheme\"", html);
        Assert.Matches("id=\"GiftMoodHours\"[^>]*min=\"1\"[^>]*max=\"168\"", html);
        Assert.Matches("id=\"MoodCacheSeconds\"[^>]*min=\"10\"[^>]*max=\"3600\"", html);
        Assert.Matches("id=\"ShareCardCacheMb\"[^>]*min=\"8\"[^>]*max=\"1024\"", html);
        Assert.Matches("id=\"ShareCardMaxAgeHours\"[^>]*min=\"1\"[^>]*max=\"720\"", html);
    }
}
