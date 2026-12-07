using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>DC-6: the <c>kc_last</c> cookie, <see cref="RememberVisitFilter"/>, the entry redirects and Forget.</summary>
public class RememberKingdomTests
{
    private const string BotAgent = "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)";

    // ---------------------------------------------------------------- the cookie value --

    [Fact]
    public void A_value_round_trips_with_and_without_an_alliance()
    {
        Assert.Equal("v1.240..", KcLastCookie.Format(240, null));
        Assert.Equal(new KcLast(240, null, null), KcLastCookie.Parse("v1.240.."));

        var value = KcLastCookie.Format(240, (241, "NAM"));
        Assert.Equal(new KcLast(240, 241, "NAM"), KcLastCookie.Parse(value));
    }

    [Fact]
    public void A_tag_in_arabic_survives()
    {
        var value = KcLastCookie.Format(240, (240, "تحالف"));
        Assert.Equal(new KcLast(240, 240, "تحالف"), KcLastCookie.Parse(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("v2.240..")]
    [InlineData("v1.240.")]
    [InlineData("v1.240...")]
    [InlineData("v1..1.")]
    [InlineData("v1.0..")]
    [InlineData("v1.-5..")]
    [InlineData("v1.+5..")]
    [InlineData("v1.1e3..")]
    [InlineData("v1.99999999999..")]
    public void A_forged_or_damaged_value_remembers_nothing(string? value) => Assert.Null(KcLastCookie.Parse(value));

    [Theory]
    [InlineData("v1.240.241.!!!notbase64")]
    [InlineData("v1.240.abc.TkFN")]
    [InlineData("v1.240.241.")]
    [InlineData("v1.240.0.TkFN")]
    [InlineData("v1.240.<script>.alert(1)")]
    public void A_damaged_alliance_part_keeps_the_kingdom_and_drops_the_alliance(string value) =>
        Assert.Equal(new KcLast(240, null, null), KcLastCookie.Parse(value));

    [Fact]
    public void A_tag_is_capped_at_24_characters_and_never_holds_control_characters()
    {
        string Value(string tag) => $"v1.240.240.{WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(tag))}";

        Assert.Equal(new KcLast(240, 240, new string('A', 24)), KcLastCookie.Parse(Value(new string('A', 24))));
        Assert.Equal(new KcLast(240, null, null), KcLastCookie.Parse(Value(new string('A', 25))));
        Assert.Equal(new KcLast(240, null, null), KcLastCookie.Parse(Value("NA\nM")));
        Assert.Equal(new KcLast(240, null, null), KcLastCookie.Parse(Value("   ")));
        // Writing refuses a too-long tag the same way.
        Assert.Equal("v1.240..", KcLastCookie.Format(240, (240, new string('A', 25))));
    }

    [Fact]
    public void A_very_long_value_is_dropped_without_parsing() =>
        Assert.Null(KcLastCookie.Parse("v1.240.240." + new string('A', KcLastCookie.MaxValueLength)));

    // ---------------------------------------------------------------- harness --

    private static FakeMightPulseClient Fake()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(MightPulseStatus.NotFound);
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        return fake;
    }

    private static SiteFactory Site(FakeMightPulseClient? fake = null) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake ?? Fake()));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> GetAsync(SiteFactory f, string url, string? cookie = null, string? agent = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (cookie is not null)
            req.Headers.Add("Cookie", cookie);
        if (agent is not null)
            req.Headers.UserAgent.ParseAdd(agent);
        return await Client(f).SendAsync(req);
    }

    private static string? KcLastSetCookie(HttpResponseMessage res) =>
        res.Headers.TryGetValues("Set-Cookie", out var all) ? all.FirstOrDefault(c => c.StartsWith("kc_last=", StringComparison.Ordinal)) : null;

    private static Task Save(SiteFactory f, Func<SiteSettings, SiteSettings> change) =>
        Task.Run(async () =>
        {
            var settings = f.Services.GetRequiredService<ISiteSettingsService>();
            await settings.SaveAsync(change(await settings.GetAsync()));
        });

    // ---------------------------------------------------------------- RememberVisitFilter --

    [Fact]
    public async Task A_kingdom_page_with_data_writes_the_cookie_with_the_documented_flags()
    {
        using var f = Site();

        var res = await GetAsync(f, "/kingdoms/1241");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cookie = KcLastSetCookie(res);
        Assert.NotNull(cookie);
        Assert.StartsWith("kc_last=v1.1241..;", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"max-age={180 * 86400}", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_lifetime_follows_the_setting()
    {
        using var f = Site();
        await Save(f, s => s with { RecallDays = 7 });

        var cookie = KcLastSetCookie(await GetAsync(f, "/kingdoms/1241"));

        Assert.Contains($"max-age={7 * 86400}", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_kvk_page_remembers_the_kingdom()
    {
        using var f = Site();

        var res = await GetAsync(f, "/kvk/1241");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.StartsWith("kc_last=v1.1241..;", KcLastSetCookie(res));
    }

    [Fact]
    public async Task An_alliance_page_remembers_the_kingdom_and_the_alliance()
    {
        using var f = Site();

        var res = await GetAsync(f, "/alliances/1241/ABC");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var value = Uri.UnescapeDataString(KcLastSetCookie(res)!.Split(';')[0]["kc_last=".Length..]);
        Assert.Equal(new KcLast(1241, 1241, "ABC"), KcLastCookie.Parse(value));
    }

    [Fact]
    public async Task A_not_found_page_and_an_invalid_number_write_nothing()
    {
        var fake = Fake();
        fake.Kingdom.Returns(MightPulseStatus.NotFound);
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        fake.Alliance.Returns(MightPulseStatus.NotFound);
        using var f = Site(fake);

        foreach (var url in new[] { "/kingdoms/1241", "/kvk/1241", "/alliances/1241/ABC", "/kingdoms/0", "/kvk/0" })
        {
            var res = await GetAsync(f, url);
            Assert.Null(KcLastSetCookie(res));
        }
    }

    [Fact]
    public async Task Pages_that_are_not_a_kingdom_page_write_nothing()
    {
        using var f = Site();

        foreach (var url in new[] { "/kingdoms", "/kvk/go?kid=1241", "/kvk/matchups", "/alliances", "/"})
            Assert.Null(KcLastSetCookie(await GetAsync(f, url)));
    }

    [Fact]
    public async Task A_bot_never_gets_the_cookie()
    {
        using var f = Site();

        var res = await GetAsync(f, "/kingdoms/1241", agent: BotAgent);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Null(KcLastSetCookie(res));
    }

    [Fact]
    public async Task Switched_off_nothing_is_written_and_a_cookie_is_ignored()
    {
        using var f = Site();
        await Save(f, s => s with { RecallEnabled = false });

        Assert.Null(KcLastSetCookie(await GetAsync(f, "/kingdoms/1241")));
        var res = await GetAsync(f, "/kvk", cookie: "kc_last=v1.241..");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task A_kingdom_only_visit_keeps_the_remembered_alliance_and_a_new_alliance_replaces_it()
    {
        using var f = Site();

        var res = await GetAsync(f, "/kingdoms/1241", cookie: "kc_last=v1.241.241.TkFN");
        var kept = KcLastCookie.Parse(Uri.UnescapeDataString(KcLastSetCookie(res)!.Split(';')[0]["kc_last=".Length..]));
        Assert.Equal(new KcLast(1241, 241, "NAM"), kept);

        var kvk = await GetAsync(f, "/kvk/1241", cookie: "kc_last=v1.241.241.TkFN");
        Assert.Equal(new KcLast(1241, 241, "NAM"), KcLastCookie.Parse(Uri.UnescapeDataString(KcLastSetCookie(kvk)!.Split(';')[0]["kc_last=".Length..])));

        var replaced = await GetAsync(f, "/alliances/1241/ABC", cookie: "kc_last=v1.241.241.TkFN");
        Assert.Equal(new KcLast(1241, 1241, "ABC"), KcLastCookie.Parse(Uri.UnescapeDataString(KcLastSetCookie(replaced)!.Split(';')[0]["kc_last=".Length..])));
    }

    [Theory]
    [InlineData("signed-in")]
    [InlineData("plan:supporter")]
    public async Task Live_now_is_not_loaded_unless_the_matchups_gate_is_open(string audience)
    {
        using var f = Site();
        await SeedPairingsAsync(f, 3);
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("kvk.matchups", audience);

        var html = await (await GetAsync(f, "/kvk")).Content.ReadAsStringAsync();

        Assert.Contains("Which kingdom are you in?", html);
        Assert.DoesNotContain("data-kvk-live", html);
        Assert.DoesNotContain("href=\"/kvk/1\"", html);
    }

    // ---------------------------------------------------------------- entry pages --

    [Fact]
    public async Task Kvk_opens_on_the_remembered_kingdom()
    {
        using var f = Site();

        var res = await GetAsync(f, "/kvk", cookie: "kc_last=v1.241..");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/kvk/241", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_personal_or_site_kingdom_order_is_personal_then_remembered_then_site()
    {
        using var f = Site();
        await Save(f, s => s with { HomeKingdomId = 2585 });

        // Remembered beats the site's home ...
        Assert.Equal("/kvk/241", (await GetAsync(f, "/kvk", cookie: "kc_last=v1.241..")).Headers.Location!.OriginalString);
        // ... which still answers when nothing is remembered or the cookie is garbage.
        Assert.Equal("/kvk/2585", (await GetAsync(f, "/kvk")).Headers.Location!.OriginalString);
        Assert.Equal("/kvk/2585", (await GetAsync(f, "/kvk", cookie: "kc_last=v1.<b>..")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Kvk_without_a_kingdom_shows_the_pick_page_with_live_pairings()
    {
        using var f = Site();
        await SeedPairingsAsync(f, 5);

        var res = await GetAsync(f, "/kvk", cookie: "kc_last=garbage");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("Which kingdom are you in?", html);
        Assert.Contains("data-kvk-live", html);
        Assert.Contains("Live now", html);
        Assert.Contains("href=\"/kvk/1\"", html);
        Assert.Contains("href=\"/kvk/3\"", html);
        // One row per pairing: kingdom 2 is the other side of 1, so it has no row of its own.
        Assert.DoesNotContain("href=\"/kvk/2\"", html);
    }

    [Fact]
    public async Task The_number_of_live_pairings_is_a_setting_and_zero_hides_the_list()
    {
        using var f = Site();
        await SeedPairingsAsync(f, 10);
        await Save(f, s => s with { KvkEntryLiveRows = 2 });

        var two = await (await GetAsync(f, "/kvk")).Content.ReadAsStringAsync();
        Assert.Equal(2, Regex.Matches(two, "href=\"/kvk/\\d+\"").Count);

        await Save(f, s => s with { KvkEntryLiveRows = 0 });
        var none = await (await GetAsync(f, "/kvk")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-kvk-live", none);
    }

    [Fact]
    public async Task Kingdoms_pins_the_remembered_kingdom_and_offers_forget()
    {
        using var f = Site();

        var plain = await (await GetAsync(f, "/kingdoms")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-kingdom-pinned", plain);

        var res = await GetAsync(f, "/kingdoms", cookie: "kc_last=v1.241.241.TkFN");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("data-kingdom-pinned", html);
        Assert.Contains("Your kingdom: K241", html);
        Assert.Contains("Last kingdom you viewed", html);
        Assert.Contains("action=\"/appearance/forget\"", html);
        Assert.Contains("This device remembers kingdom 241 and [NAM].", html);
        // The header chip reads the same and says where it came from.
        Assert.Contains("#241", html);
        Assert.Contains("data-kchip-source=\"remembered\"", html);
    }

    [Fact]
    public async Task Kingdoms_pins_the_site_kingdom_without_the_remembered_note()
    {
        using var f = Site();
        await Save(f, s => s with { HomeKingdomId = 2585 });

        var html = await (await GetAsync(f, "/kingdoms")).Content.ReadAsStringAsync();

        Assert.Contains("Your kingdom: K2585", html);
        Assert.DoesNotContain("Last kingdom you viewed", html);
        Assert.DoesNotContain("action=\"/appearance/forget\"", html);
    }

    [Fact]
    public async Task Alliance_opens_on_the_remembered_alliance_or_falls_back_to_the_alliances_page()
    {
        using var f = Site();

        var go = await GetAsync(f, "/alliance", cookie: "kc_last=v1.241.241.TkFN");
        Assert.Equal(HttpStatusCode.Redirect, go.StatusCode);
        Assert.Equal("/alliances/241/NAM", go.Headers.Location!.OriginalString);

        // A kingdom without an alliance, or nothing at all, lands on the alliances page.
        Assert.Equal("/intel?type=alliances&pick=mine", (await GetAsync(f, "/alliance", cookie: "kc_last=v1.241..")).Headers.Location!.OriginalString);
        Assert.Equal("/intel?type=alliances&pick=mine", (await GetAsync(f, "/alliance")).Headers.Location!.OriginalString);

        await Save(f, s => s with { HomeKingdomId = 2585, HomeAllianceTag = "SIT" });
        Assert.Equal("/alliances/2585/SIT", (await GetAsync(f, "/alliance")).Headers.Location!.OriginalString);
    }

    // ---------------------------------------------------------------- Forget --

    [Fact]
    public async Task Forget_deletes_the_cookie_and_returns_inside_the_site_only()
    {
        using var f = Site();
        var (token, jar) = await TokenAsync(f);

        var res = await ForgetAsync(f, token, jar, "/kingdoms");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/kingdoms", res.Headers.Location!.OriginalString);
        var gone = KcLastSetCookie(res);
        Assert.NotNull(gone);
        Assert.StartsWith("kc_last=;", gone);
        Assert.Contains("1970", gone);

        var outside = await ForgetAsync(f, token, jar, "https://evil.example/");
        Assert.Equal("/", outside.Headers.Location!.OriginalString);

        // After Forget the browser sends no cookie, so /kvk is the pick page again.
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(f, "/kvk")).StatusCode);
    }

    [Fact]
    public async Task Forget_without_an_antiforgery_token_is_refused()
    {
        using var f = Site();
        using var post = new HttpRequestMessage(HttpMethod.Post, "/appearance/forget")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["returnUrl"] = "/" }),
        };

        var res = await Client(f).SendAsync(post);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    private static async Task<(string Token, string Jar)> TokenAsync(SiteFactory f)
    {
        var page = await GetAsync(f, "/kingdoms", cookie: "kc_last=v1.241..");
        var html = await page.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        var jar = string.Join("; ", page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]).Append("kc_last=v1.241.."));
        return (token, jar);
    }

    private static async Task<HttpResponseMessage> ForgetAsync(SiteFactory f, string token, string jar, string returnUrl)
    {
        using var post = new HttpRequestMessage(HttpMethod.Post, "/appearance/forget")
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string> { ["returnUrl"] = returnUrl, ["__RequestVerificationToken"] = token }
            ),
        };
        post.Headers.Add("Cookie", jar);
        return await Client(f).SendAsync(post);
    }

    // ---------------------------------------------------------------- data --

    /// <summary>Kingdoms 1..<paramref name="count"/>, paired 1-2, 3-4, ... in the stored season.</summary>
    private static async Task SeedPairingsAsync(SiteFactory f, int count)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM kvk_matchups");
        var dto = new KvkMatchupsDto
        {
            Season = 23,
            Stage = "resurrection",
            Matchups = Enumerable
                .Range(1, count * 2)
                .Select(k => new KvkMatchupDto { Kingdom = k, KingdomName = $"K{k}", Opponent = k % 2 == 1 ? k + 1 : k - 1, OpponentName = $"O{k}" })
                .ToList(),
        };
        await f.Services.GetRequiredService<KvkMatchupIndex>().SyncAsync(dto, new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero), CancellationToken.None);
    }
}
