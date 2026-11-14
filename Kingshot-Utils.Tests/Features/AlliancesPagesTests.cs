using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class AlliancesPagesTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await Client(f).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static AllianceDto Full() => TestFixtures.Load<AllianceDto>("alliance_full.json");

    [Fact]
    public async Task Index_shows_lookup_and_compare_forms_without_api_calls()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/alliances/lookup\"", html);
        Assert.Contains("action=\"/alliances/compare\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Lookup_redirects_to_details_keeping_case_and_encoding()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await Client(f).GetAsync("/alliances/lookup?kid=1241&tag=A%26b");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/alliances/1241/A%26b", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Invalid_lookup_shows_validation_and_makes_no_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/lookup?kid=abc&tag=");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceLookup\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Details_route_preserves_tag_case_and_encoding()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, _) = await GetAsync(f, "/alliances/1241/A%26b");

        Assert.Equal(HttpStatusCode.OK, status);
        var req = Assert.Single(fake.AllianceRequests);
        Assert.Equal(1241, req.Kid);
        Assert.Equal("A&b", req.Tag);
    }

    [Fact]
    public async Task Details_shows_info_and_a_sortable_roster()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("NewAgeMonarchs", html);
        Assert.Contains("data-sortable", html);
        Assert.Contains("data-sort=\"num\"", html);
        Assert.Contains("ally-c", html);
        Assert.Contains("KungfuQwerty", html);
        Assert.DoesNotContain("last_active", html);
        // Unknown kills in the roster are a short dash that still reads "Not available".
        Assert.Matches(
            "<td class=\"cell-num cell-wide\" data-value=\"\"><span class=\"na na--mark\" title=\"Not available\"><span aria-hidden=\"true\">(—|&#x2014;)</span><span class=\"visually-hidden\">Not available</span></span></td>",
            html
        );
        // On phones Kills and Town Center ride as a second line under Power in the same row.
        Assert.Matches(
            @"<td class=""cell-num"" data-value=""948555769"">\s*<data[^>]*>949M</data>\s*<span class=""cell-sub roster-sub"" data-roster-sub>\s*<span class=""roster-sub-item"">Kills <data class=""num"" title=""110,591,010"" value=""110591010"">111M</data></span>\s*<span class=""roster-sub-item"">Town Center <data class=""num"" value=""70"">70</data></span>",
            html
        );
        Assert.Matches(@"<th scope=""col"" class=""cell-num cell-wide"" data-sort=""num""", html);
        Assert.Contains("data-sort-proxy=\"3\" aria-controls=\"roster-table\"", html);
        Assert.Contains("data-sort-proxy=\"4\" aria-controls=\"roster-table\"", html);
        // The stat cards above keep the words.
        Assert.DoesNotMatch("<td[^>]*><span class=\"na\">", html);
    }

    [Fact]
    public async Task Roster_links_to_player_pages()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Contains("dir=\"auto\"", html);
    }

    [Fact]
    public async Task Unknown_alliance_shows_not_found_message()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/ZZZ");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("data-problem=\"NotFound\"", html);
    }

    [Fact]
    public async Task Pending_alliance_adds_retry_after_meta()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Result = new(MightPulseStatus.Pending, null, RetryAfter: TimeSpan.FromSeconds(7));
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("name=\"retry-after\" content=\"7\"", html);
    }

    [Fact]
    public async Task Bad_tag_shows_validation_without_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/AVERYLONGTAGNAME");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceLookup\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_with_bad_param_shows_validation()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/compare?a=foo&b=1250:XyZ");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceCompare\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_renders_both_sides_with_buckets_and_tags_as_given()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/compare?a=1241:NAM&b=1250:XyZ");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, fake.AllianceRequests.Count);
        Assert.Contains(fake.AllianceRequests, r => r.Kid == 1250 && r.Tag == "XyZ");
        Assert.Contains("≤20", html);
        Assert.Contains("21–24", html);
        Assert.Contains("25–29", html);
        Assert.Contains("30&#x2B;", html); // Razor encodes the plus sign
        Assert.Contains("ally-c", html);
    }

    [Fact]
    public async Task Details_renders_in_arabic_rtl()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/NAM", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
    }
}
