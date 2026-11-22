using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class SiteSettingsNameTests
{
    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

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
    }

    [Fact]
    public async Task Layout_names_the_site_in_the_visitors_language()
    {
        using var f = new SiteFactory();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/players");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");

        var arHtml = await (await Client(f).SendAsync(req)).Content.ReadAsStringAsync();
        var enHtml = await Client(f).GetStringAsync("/players");

        Assert.Matches("<title>[^<]*· قيادة المملكة</title>", arHtml);
        Assert.Contains("<meta property=\"og:site_name\" content=\"قيادة المملكة\"", arHtml);
        Assert.Matches("<title>[^<]*· Kingdom Command</title>", enHtml);
        Assert.Contains("<meta property=\"og:site_name\" content=\"Kingdom Command\"", enHtml);
    }
}
