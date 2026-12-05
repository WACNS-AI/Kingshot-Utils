using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// Every response carries the security headers (a script policy of 'self' only, no framing, no MIME sniffing), and
/// pages carry link-preview tags so a link pasted in alliance chat shows what it points to.
/// </summary>
public class HeadersAndPreviewsTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string Header(HttpResponseMessage res, string name) =>
        res.Headers.TryGetValues(name, out var v) ? string.Join(",", v)
        : res.Content.Headers.TryGetValues(name, out var c) ? string.Join(",", c)
        : "";

    [Theory]
    [InlineData("/privacy")]
    [InlineData("/css/app.css")]
    [InlineData("/no-such-page")]
    public async Task Every_response_carries_the_security_headers(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await Client(f).GetAsync(url);

        Assert.Equal("nosniff", Header(res, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(res, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Header(res, "Referrer-Policy"));
        Assert.Contains("camera=()", Header(res, "Permissions-Policy"));
        var csp = Header(res, "Content-Security-Policy");
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("'unsafe-eval'", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.Contains("base-uri 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("img-src 'self' https: data:", csp);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/players")]
    [InlineData("/privacy")]
    [InlineData("/signin")]
    public async Task Pages_have_no_inline_scripts_or_handlers_the_policy_would_block(string url)
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var html = await (await Client(f).GetAsync(url)).Content.ReadAsStringAsync();

        Assert.DoesNotMatch(new Regex(@"<script(?![^>]*\bsrc=)[^>]*>", RegexOptions.IgnoreCase), html);
        Assert.DoesNotMatch(new Regex(@"\son[a-z]+\s*=\s*[""']", RegexOptions.IgnoreCase), html);
        Assert.DoesNotContain("javascript:", html);
    }

    [Fact]
    public async Task Every_page_has_site_preview_tags()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var html = await (await Client(f).GetAsync("/players")).Content.ReadAsStringAsync();

        Assert.Contains("<meta property=\"og:site_name\" content=\"Kingdom Command\"", html);
        Assert.Contains("<meta property=\"og:title\" content=\"Scout\"", html);
        Assert.Matches("<meta name=\"description\" content=\"[^\"]+\"", html);
        Assert.Matches("<meta property=\"og:url\" content=\"http://localhost/players\"", html);
        // No image of its own: the brand card, shown large.
        Assert.Matches("<meta property=\"og:image\" content=\"http://localhost/img/k/og-default.png\\?v=[A-Za-z0-9_-]+\"", html);
        Assert.Contains("<meta name=\"twitter:card\" content=\"summary_large_image\"", html);
    }

    [Fact]
    public async Task Every_page_carries_the_logo_icons_and_manifest()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var client = Client(f);

        var html = await (await client.GetAsync("/players")).Content.ReadAsStringAsync();
        // The default theme is Auto, so the crest is a picture: the on-dark mark under a dark device, the plain mark otherwise.
        // Decorative (alt=""): the site name follows it.
        Assert.Contains("<source media=\"(prefers-color-scheme: dark)\" srcset=\"/img/k/mark-on-dark.svg\"", html);
        Assert.Matches("<img class=\"k-brand-mark\" src=\"/img/k/mark.svg\\?v=[A-Za-z0-9_-]+\" alt=\"\"", html);
        Assert.Matches("<link rel=\"icon\" href=\"/img/k/favicon.svg\\?v=[A-Za-z0-9_-]+\" type=\"image/svg\\+xml\"", html);
        Assert.Matches("<link rel=\"apple-touch-icon\" href=\"/img/k/apple-touch-icon.png\\?v=[A-Za-z0-9_-]+\"", html);
        Assert.Contains("<link rel=\"manifest\" href=\"/site.webmanifest\"", html);

        // Every file the page and the manifest point to is served.
        foreach (
            var url in new[]
            {
                "/favicon.ico",
                "/img/k/favicon.svg",
                "/img/k/mark.svg",
                "/img/k/mark-on-dark.svg",
                "/img/k/apple-touch-icon.png",
                "/img/k/icon-192.png",
                "/img/k/icon-512.png",
                "/img/k/og-default.png",
            }
        )
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Every_local_file_a_page_links_carries_its_content_version()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var html = await (await Client(f).GetAsync("/players")).Content.ReadAsStringAsync();
        var local = Regex.Matches(html, "(?:src|href)=\"(/(?:css|js|img/k|fonts|favicon)[^\"]*)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(local);
        Assert.All(local, url => Assert.Matches("\\?v=[A-Za-z0-9_-]+$", url));
    }

    [Fact]
    public async Task Font_preloads_match_the_stylesheet_urls()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        using var client = Client(f);
        var html = await client.GetStringAsync("/players");
        var css = await client.GetStringAsync("/css/app.min.css");
        var preloads = Regex
            .Matches(html, "<link rel=\"preload\" href=\"(/fonts/[^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToList();

        Assert.NotEmpty(preloads);
        Assert.All(preloads, url => Assert.Contains(".." + url, css));
    }

    [Fact]
    public async Task Versioned_files_are_cached_for_a_year_and_unversioned_ones_are_not()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var client = Client(f);
        var html = await (await client.GetAsync("/players")).Content.ReadAsStringAsync();
        var css = Regex.Match(html, "href=\"(/css/app.min.css\\?v=[A-Za-z0-9_-]+)\"").Groups[1].Value;
        Assert.NotEmpty(css);

        var versioned = await client.GetAsync(css);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        Assert.Equal(Kingshot_Utils.Security.VersionedAssetCaching.Immutable, Header(versioned, "Cache-Control"));

        var plain = await client.GetAsync("/css/app.min.css");
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.DoesNotContain("immutable", Header(plain, "Cache-Control"));

        // A page with ?v= is not a file: it is never cached for a year.
        Assert.DoesNotContain("immutable", Header(await client.GetAsync("/players?v=1"), "Cache-Control"));
    }

    [Fact]
    public async Task The_manifest_uses_the_owners_site_name()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await f
            .Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>()
            .SaveAsync(new Kingshot_Utils.Settings.SiteSettings { SiteName = "NAM Hub" });

        var res = await Client(f).GetAsync("/site.webmanifest");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/manifest+json", res.Content.Headers.ContentType?.MediaType);
        using var json = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("NAM Hub", json.RootElement.GetProperty("name").GetString());
        Assert.Equal("#000000", json.RootElement.GetProperty("theme_color").GetString());
        Assert.Contains(json.RootElement.GetProperty("icons").EnumerateArray(), i => i.GetProperty("sizes").GetString() == "512x512");
        Assert.All(
            json.RootElement.GetProperty("icons").EnumerateArray(),
            i => Assert.Matches("\\?v=[A-Za-z0-9_-]+$", i.GetProperty("src").GetString()!) // a changed icon gets a new address
        );
    }

    [Fact]
    public async Task Player_link_preview_names_the_player_with_power_kingdom_alliance_and_avatar()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);

        var html = await (await Client(f).GetAsync("/players/183828662")).Content.ReadAsStringAsync();

        Assert.Contains("<meta property=\"og:title\" content=\"ManOfSteel\"", html);
        Assert.Contains("<meta property=\"og:description\" content=\"Power 1.03B · Kingdom 1241 · [ULU]\"", html);
        // Our own stored copy, as an absolute link; never the game's or the data provider's address.
        Assert.Matches("<meta property=\"og:image\" content=\"http://localhost/og/player/183828662.png\"", html);
        Assert.DoesNotContain("og-default.png", html); // the page's own image wins over the brand card
        Assert.Contains("<meta name=\"twitter:card\" content=\"summary_large_image\"", html);
        Assert.DoesNotContain("akamaized", html);
    }

    [Fact]
    public async Task Player_preview_reads_in_arabic()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/players/183828662");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");

        var html = await (await Client(f).SendAsync(req)).Content.ReadAsStringAsync();

        var description = Regex.Match(html, "<meta property=\"og:description\" content=\"([^\"]*)\"").Groups[1].Value;
        Assert.Contains("1241", description);
        Assert.DoesNotContain("Power", description);
        Assert.DoesNotContain("Kingdom", description);
    }

    [Fact]
    public async Task A_share_card_image_is_shown_large_with_its_size()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<Kingshot_Utils.MightPulse.Dtos.AllianceDto>("alliance_full.json"));
        using var f = FactoryWith(fake);

        var html = await (await Client(f).GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync();

        Assert.Contains("<meta property=\"og:image\" content=\"http://localhost/og/alliance/1241/NAM.png\"", html);
        Assert.Contains("<meta property=\"og:image:width\" content=\"1200\"", html);
        Assert.Contains("<meta property=\"og:image:height\" content=\"630\"", html);
        Assert.Contains("<meta name=\"twitter:card\" content=\"summary_large_image\"", html);
    }
}
