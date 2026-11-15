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
    [InlineData("/css/site.css")]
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

        Assert.Contains("<meta property=\"og:site_name\" content=\"Kingshot Utils\"", html);
        Assert.Contains("<meta property=\"og:title\" content=\"Players\"", html);
        Assert.Matches("<meta name=\"description\" content=\"[^\"]+\"", html);
        Assert.Matches("<meta property=\"og:url\" content=\"http://localhost/players\"", html);
        Assert.Contains("<meta name=\"twitter:card\" content=\"summary\"", html);
        Assert.DoesNotContain("og:image", html);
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
        Assert.Matches("<meta property=\"og:image\" content=\"http://localhost/img/[0-9a-f]{40}\"", html);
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
}
