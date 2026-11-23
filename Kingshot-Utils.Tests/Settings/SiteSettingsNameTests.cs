using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Settings;

public class SiteSettingsNameTests
{
    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpRequestMessage ArabicRequest(string path)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        return req;
    }

    /// <summary>Writes the one settings row directly, before the host (and its settings cache) starts.</summary>
    private static async Task StoreRawSettingsRowAsync(SiteFactory f, string json)
    {
        await using var conn = new MySqlConnection(f.DefaultConnectionString);
        await conn.OpenAsync();
        await using var cmd = new MySqlCommand(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            conn
        );
        cmd.Parameters.AddWithValue("@json", json);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public void NameFor_returns_arabic_name_for_ar_and_ar_SA()
    {
        var s = new SiteSettings();

        Assert.Equal("قيادة المملكة", s.NameFor("ar"));
        Assert.Equal("قيادة المملكة", s.NameFor("ar-SA"));
    }

    [Fact]
    public void NameFor_falls_back_to_SiteName_for_unknown_or_blank()
    {
        var blank = new SiteSettings
        {
            SiteName = "X",
            LocalizedSiteNames = new Dictionary<string, string> { ["ar"] = " " },
        };

        Assert.Equal("X", blank.NameFor("ar"));
        Assert.Equal("X", new SiteSettings { SiteName = "X" }.NameFor("fr"));
        Assert.Equal("Kingdom Command", new SiteSettings().NameFor("en"));
    }

    [Fact]
    public async Task Stored_settings_without_localized_names_keep_their_stored_name()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Kingshot Utils"}""" }
        );

        var s = await new SiteSettingsService(
            db,
            f.Services.GetRequiredService<Kingshot_Utils.DomainEvents.IDomainEventPublisher>()
        ).GetAsync();

        Assert.Equal("Kingshot Utils", s.SiteName);
        Assert.Equal("Kingshot Utils", s.NameFor("en"));
        Assert.Equal("Kingshot Utils", s.NameFor("ar"));
    }

    [Fact]
    public async Task Stored_row_without_localized_names_shows_its_stored_name_in_arabic()
    {
        using var f = new SiteFactory();
        await StoreRawSettingsRowAsync(f, """{"siteName":"Kingshot Utils"}""");

        var html = await (await Client(f).SendAsync(ArabicRequest("/players"))).Content.ReadAsStringAsync();

        Assert.Matches("<title>[^<]*· Kingshot Utils</title>", html);
        Assert.Contains("<meta property=\"og:site_name\" content=\"Kingshot Utils\"", html);
        Assert.DoesNotContain("قيادة المملكة", html);
    }

    [Fact]
    public async Task Fresh_install_shows_the_arabic_name_in_arabic_and_the_english_name_in_english()
    {
        using var f = new SiteFactory();

        var arHtml = await (await Client(f).SendAsync(ArabicRequest("/players"))).Content.ReadAsStringAsync();
        var enHtml = await Client(f).GetStringAsync("/players");

        Assert.Matches("<title>[^<]*· قيادة المملكة</title>", arHtml);
        Assert.Contains("<meta property=\"og:site_name\" content=\"قيادة المملكة\"", arHtml);
        Assert.Matches("<title>[^<]*· Kingdom Command</title>", enHtml);
        Assert.Contains("<meta property=\"og:site_name\" content=\"Kingdom Command\"", enHtml);
    }
}
