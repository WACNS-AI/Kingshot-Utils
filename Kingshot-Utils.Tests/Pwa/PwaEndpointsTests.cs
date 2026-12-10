using System.Net;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Pwa;

/// <summary>The install feature over HTTP (S6-3): the manifest, the service worker, the offline page and the owner's switch.</summary>
public class PwaEndpointsTests
{
    private static SiteFactory Factory() => new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task Save(SiteFactory f, Func<SiteSettings, SiteSettings> change)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    [Fact]
    public async Task Manifest_is_installable_and_matches_the_night_design()
    {
        using var f = Factory();
        var res = await Client(f).GetAsync("/site.webmanifest");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/manifest+json", res.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var m = json.RootElement;
        Assert.Equal("/", m.GetProperty("id").GetString());
        Assert.Equal("/?source=pwa", m.GetProperty("start_url").GetString());
        Assert.Equal("standalone", m.GetProperty("display").GetString());
        Assert.Equal("en", m.GetProperty("lang").GetString());
        Assert.Equal("ltr", m.GetProperty("dir").GetString());
        Assert.False(string.IsNullOrWhiteSpace(m.GetProperty("description").GetString()));
        Assert.Equal(["games", "utilities"], m.GetProperty("categories").EnumerateArray().Select(c => c.GetString()).ToArray());
        Assert.Equal("#000000", m.GetProperty("theme_color").GetString()); // the Night ground
        Assert.Equal("#000000", m.GetProperty("background_color").GetString());

        var icons = m.GetProperty("icons").EnumerateArray().ToList();
        Assert.Contains(icons, i => i.GetProperty("purpose").GetString() == "any" && i.GetProperty("sizes").GetString() == "192x192");
        Assert.Contains(icons, i => i.GetProperty("purpose").GetString() == "any" && i.GetProperty("sizes").GetString() == "512x512");
        var maskable = Assert.Single(icons, i => i.GetProperty("purpose").GetString() == "maskable");
        Assert.StartsWith("/img/k/icon-maskable-512.png?v=", maskable.GetProperty("src").GetString());
        // No icon claims both purposes: a padded maskable image would look small as a plain icon.
        Assert.DoesNotContain(icons, i => i.GetProperty("purpose").GetString()!.Contains("any maskable"));
        // Every icon the manifest names is served.
        foreach (var icon in icons)
            Assert.Equal(HttpStatusCode.OK, (await Client(f).GetAsync(icon.GetProperty("src").GetString())).StatusCode);
    }

    [Fact]
    public async Task Manifest_shortcuts_list_only_pages_that_exist()
    {
        using var f = Factory();
        using var json = JsonDocument.Parse(await Client(f).GetStringAsync("/site.webmanifest"));
        var shortcuts = json.RootElement.GetProperty("shortcuts").EnumerateArray().ToList();

        // Gift codes, the schedule page (S7-a) and the notifications page (S6-2), in that order.
        Assert.Equal(["/gift-codes?source=pwa", "/schedule?source=pwa", "/notifications?source=pwa"], shortcuts.Select(s => s.GetProperty("url").GetString()));
        Assert.Equal("Gift codes", shortcuts[0].GetProperty("name").GetString());
        Assert.Equal("Schedule", shortcuts[1].GetProperty("name").GetString());
        Assert.Equal("Notifications", shortcuts[2].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Manifest_follows_an_arabic_default_language()
    {
        using var f = Factory();
        await Save(f, s => s with { DefaultCulture = "ar" });
        using var json = JsonDocument.Parse(await Client(f).GetStringAsync("/site.webmanifest"));

        Assert.Equal("ar", json.RootElement.GetProperty("lang").GetString());
        Assert.Equal("rtl", json.RootElement.GetProperty("dir").GetString());
        Assert.Equal("رموز الهدايا", json.RootElement.GetProperty("shortcuts")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Service_worker_is_served_fresh_with_whole_site_scope()
    {
        using var f = Factory();
        var res = await Client(f).GetAsync("/sw.js");
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/javascript", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-cache", string.Join(",", res.Headers.GetValues("Cache-Control")));
        Assert.Equal("/", string.Join(",", res.Headers.GetValues("Service-Worker-Allowed")));
        Assert.Contains("\"offlineUrl\":\"/offline\"", body);
        Assert.Contains("\"networkTimeoutMs\":0", body);
        Assert.Contains("\"maxStaticEntries\":120", body);
        Assert.Matches("\"precache\":\\[\"/offline\",\"/img/k/mark-on-dark.svg\\?v=[A-Za-z0-9_-]+\"", body);
    }

    [Fact]
    public async Task Service_worker_takes_the_owners_settings()
    {
        using var f = Factory();
        await Save(f, s => s with { PwaNetworkTimeoutMs = 15000, PwaMaxStaticEntries = 50 });
        var body = await Client(f).GetStringAsync("/sw.js");

        Assert.Contains("\"networkTimeoutMs\":15000", body);
        Assert.Contains("\"maxStaticEntries\":50", body);
    }

    [Fact]
    public async Task Switched_off_the_worker_removes_itself_and_the_page_drops_the_manifest_and_script()
    {
        using var f = Factory();
        var on = await Client(f).GetStringAsync("/privacy");
        Assert.Contains("<link rel=\"manifest\" href=\"/site.webmanifest\"", on);
        Assert.Contains("/js/k/pwa.js?v=", on);
        Assert.Contains("data-pwa-install", on);

        await Save(f, s => s with { PwaEnabled = false });
        var worker = await Client(f).GetStringAsync("/sw.js");
        Assert.Contains("registration.unregister()", worker);
        Assert.DoesNotContain("addEventListener('fetch'", worker);

        var off = await Client(f).GetStringAsync("/privacy");
        Assert.DoesNotContain("rel=\"manifest\"", off);
        Assert.DoesNotContain("pwa.js", off);
        Assert.DoesNotContain("data-pwa-install", off);
    }

    [Fact]
    public async Task Offline_page_is_anonymous_bilingual_and_has_no_scripts_or_data()
    {
        using var f = Factory();
        var res = await Client(f).GetAsync("/offline");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("You're offline", html.Replace("&#x27;", "'"));
        Assert.Contains("أنت غير متصل بالإنترنت", html);
        Assert.Contains("lang=\"ar\" dir=\"rtl\"", html);
        Assert.Contains("Try again", html);
        Assert.Contains("حاول مرة أخرى", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("Set-Cookie", string.Join(",", res.Headers.Select(h => h.Key)));
    }

    [Fact]
    public void Request_log_treats_the_worker_and_manifest_as_static_files()
    {
        Assert.True(Kingshot_Utils.Traffic.RequestLogMiddleware.IsStatic("/sw.js"));
        Assert.True(Kingshot_Utils.Traffic.RequestLogMiddleware.IsStatic("/site.webmanifest"));
    }
}
