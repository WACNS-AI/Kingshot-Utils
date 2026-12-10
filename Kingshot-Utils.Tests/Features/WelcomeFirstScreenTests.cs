using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>DC-5: Welcome (no kingdom known) and Home for a remembered kingdom.</summary>
public class WelcomeFirstScreenTests
{
    private static SiteFactory Site(FakeMightPulseClient fake) => new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? cookie = null, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        var cookies = new List<string>();
        if (cookie is not null)
            cookies.Add(cookie);
        if (culture is not null)
            cookies.Add($".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        if (cookies.Count > 0)
            req.Headers.Add("Cookie", string.Join("; ", cookies));
        var res = await f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static Task Save(SiteFactory f, SiteSettings s) => f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(s);

    [Fact]
    public async Task Welcome_shows_kingdom_field_codes_reset_and_search_and_no_not_set_up_sentence()
    {
        var fake = new FakeMightPulseClient();
        using var f = Site(fake);
        var store = f.Services.GetRequiredService<GiftCodeStore>();
        await store.AddByOwnerAsync("WELCOME1", null);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-welcome", html);
        Assert.Contains("Gift codes, KvK and alliance intel for Kingshot, on your phone.", html);
        Assert.Matches("action=\"/kingdoms/go\"[\\s\\S]*?inputmode=\"numeric\"", html);
        Assert.Contains("Open my kingdom", html);
        Assert.Contains("WELCOME1", html);
        Assert.Contains("data-welcome-reset", html);
        Assert.Contains("action=\"/intel\"", html);
        Assert.DoesNotContain("isn't set up", html);
        Assert.DoesNotContain("Check back soon", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Welcome_codes_follow_the_setting_and_zero_hides_the_card()
    {
        using var f = Site(new FakeMightPulseClient());
        var store = f.Services.GetRequiredService<GiftCodeStore>();
        foreach (var c in new[] { "CODEAAA1", "CODEBBB2", "CODECCC3" })
            await store.AddByOwnerAsync(c, null);

        await Save(f, new SiteSettings { WelcomeCodesShown = 2 });
        var (_, two) = await GetAsync(f, "/");
        Assert.Equal(2, Regex.Matches(two, "class=\"k-code-chip\"").Count);

        await Save(f, new SiteSettings { WelcomeCodesShown = 0 });
        var (_, none) = await GetAsync(f, "/");
        Assert.DoesNotContain("data-welcome-codes", none);
        Assert.Contains("data-welcome-reset", none);
    }

    [Fact]
    public async Task Welcome_reads_in_arabic()
    {
        using var f = Site(new FakeMightPulseClient());
        var (_, html) = await GetAsync(f, "/", culture: "ar");

        Assert.Contains("افتح مملكتي", html);
        Assert.Contains("في أي مملكة أنت؟", html);
    }

    [Fact]
    public async Task A_remembered_kingdom_opens_home_for_it_with_the_lead_and_a_change_link()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Events.Returns(new KingdomEventsDto { Kid = 241, Categories = [] });
        using var f = Site(fake);

        var (status, html) = await GetAsync(f, "/", cookie: $"{KcLastCookie.Name}={KcLastCookie.Format(241, null)}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-welcome", html);
        Assert.Contains("data-home-remembered", html);
        Assert.Contains("Kingdom 241, the last kingdom you viewed.", html);
        Assert.Contains("href=\"/kingdoms#kingdom-kid\"", html);
    }

    [Fact]
    public async Task A_forged_cookie_falls_back_to_welcome()
    {
        using var f = Site(new FakeMightPulseClient());
        var (_, html) = await GetAsync(f, "/", cookie: $"{KcLastCookie.Name}=garbage");
        Assert.Contains("data-welcome", html);
    }

    [Fact]
    public async Task Recall_off_ignores_the_cookie()
    {
        using var f = Site(new FakeMightPulseClient());
        await Save(f, new SiteSettings { RecallEnabled = false });
        var (_, html) = await GetAsync(f, "/", cookie: $"{KcLastCookie.Name}={KcLastCookie.Format(241, null)}");
        Assert.Contains("data-welcome", html);
    }

    [Theory]
    [InlineData("everyone")]
    [InlineData("off")]
    [InlineData("signed-in")]
    [InlineData("plan:supporter")]
    public async Task A_remembered_alliance_is_named_on_home_and_never_loads_the_alliance_card(string access)
    {
        // S9-c removed the alliance card from Home: the remembered line stays, and whatever the alliance page's access is, Home draws no alliance section.
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Events.Returns(new KingdomEventsDto { Kid = 1241, Categories = [] });
        using var f = Site(fake);
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("alliance.lookup", access);

        var (_, html) = await GetAsync(f, "/", cookie: $"{KcLastCookie.Name}={KcLastCookie.Format(1241, (1241, "NAM"))}");

        Assert.Contains("data-home-remembered", html);
        Assert.DoesNotContain("data-section=\"alliance\"", html);
    }
}
