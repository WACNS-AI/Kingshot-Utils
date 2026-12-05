using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class PlayersPagesTests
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

    private static PlayerDto FullPlayer() => TestFixtures.Load<PlayerDto>("player_full.json");

    [Fact]
    public async Task Index_shows_lookup_and_compare_forms()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/players/lookup\"", html);
        Assert.Contains("action=\"/players/compare\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Invalid_lookup_shows_validation_and_makes_no_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        // No letters, so not a name; and not a valid id. (Text with letters is a name and goes to the search.)
        var (status, html) = await GetAsync(f, "/players/lookup?id=%2312");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Enter a governor ID (5 to 12 digits) or at least two letters of a name.", html);
        Assert.Contains("value=\"#12\"", html); // the entry is kept so it can be corrected
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Valid_lookup_redirects_to_the_normalized_profile()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var res = await Client(f).GetAsync("/players/lookup?id=%D9%A1%D9%A2%20345678"); // "١٢ 345678"

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/players/12345678", res.Headers.Location!.OriginalString);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Invalid_profile_id_shows_validation_and_makes_no_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/12ab");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Enter a governor ID (5 to 12 digits) or at least two letters of a name.", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Pending_player_renders_retry_meta_not_not_found()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<meta name=\"retry-after\" content=\"7\"", html);
        Assert.Contains("data-problem=\"Pending\"", html);
        Assert.Contains("This is being fetched for the first time", html);
        // What core.js shows once its automatic reloads stop: the stalled sentence and a hidden Reload button.
        Assert.Contains("data-stalled-text=\"This is taking longer than usual. Reload the page to check again.\"", html);
        Assert.Matches("<button[^>]*data-reload[^>]*hidden[^>]*>[ \t\r\n]*Reload[ \t\r\n]*</button>", html);
        Assert.DoesNotContain("data-problem=\"NotFound\"", html);
    }

    [Fact]
    public async Task Pending_without_retry_after_defaults_to_five_seconds()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(MightPulseStatus.Pending);
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/players/183828662");

        Assert.Contains("<meta name=\"retry-after\" content=\"5\"", html);
    }

    [Fact]
    public async Task Profile_renders_heroes_and_null_stats_as_not_available()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(FullPlayer());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("ManOfSteel", html);
        Assert.Contains("dir=\"auto\"", html);
        Assert.Contains("href=\"/kingdoms/1241\"", html);
        Assert.Contains("href=\"/alliances/1241/ULU\"", html);
        Assert.Contains("Long Fei", html);
        Assert.Contains("Immortal&#x27;s Flask", html);
        Assert.Contains(
            Kingshot_Utils.Features.Images.ImageStore.PathPrefix
                + Kingshot_Utils.Features.Images.ImageStore.Hash("https://api.mightpulse.com/assets/icons/hero_headpic_50024.png"),
            html
        );
        Assert.DoesNotContain("mightpulse", html, StringComparison.OrdinalIgnoreCase); // no image address, credit or link
        Assert.Contains("data-stat=\"vip\"", html);
        Assert.Matches(
            "data-stat=\"vip\"[^>]*>\\s*<div class=\"k-stat\">\\s*<p class=\"k-stat__label\">[^<]*</p>\\s*<p class=\"k-stat__value k-num\"><span dir=\"ltr\">Not available</span>",
            html
        );
        Assert.Contains("Hidden by the player", html);
        Assert.Contains("1,032,701,402", html); // exact value stays available beside the compact one
        Assert.DoesNotContain("<meta name=\"retry-after\"", html);
    }

    [Fact]
    public async Task Profile_never_shows_activity_fields()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(FullPlayer());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/players/183828662");

        Assert.DoesNotContain("last_login", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("last_active", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Last active", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("58d ago", html);
        Assert.DoesNotContain("Online", html);
    }

    [Fact]
    public async Task Stale_profile_shows_outdated_badge()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Result = new(MightPulseStatus.Ok, FullPlayer(), IsStale: true, AgeSeconds: 1800);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Data may be outdated", html);
        Assert.Contains("Updated 30 minutes ago", html);
        Assert.Contains("ManOfSteel", html);
    }

    [Fact]
    public async Task Unavailable_with_no_cache_renders_friendly_message_with_200_not_500()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(MightPulseStatus.Unavailable);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-problem=\"Unavailable\"", html);
        Assert.Contains("Game data isn&#x27;t available right now", html);
        Assert.DoesNotContain("<meta name=\"retry-after\"", html);
    }

    [Fact]
    public async Task Unknown_player_renders_not_found_with_404()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/12345678");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("data-problem=\"NotFound\"", html);
        Assert.Contains("action=\"/players/lookup\"", html); // a way to try again
    }

    [Fact]
    public async Task Profile_renders_in_arabic()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(FullPlayer());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/183828662", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("الأبطال", html); // Players.Heroes
        Assert.Contains("ManOfSteel", html);
    }

    [Fact]
    public async Task Compare_uses_single_batch_call()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Returns(TestFixtures.Load<PlayersBatchDto>("players_batch.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/compare?ids=134423818,182042648%0A177028650");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, fake.PlayersBatch.Calls);
        Assert.Equal(0, fake.Player.Calls);
        Assert.Contains("KungfuQwerty", html);
        Assert.Contains("Vague88", html);
        Assert.Contains("data-sort=\"num\"", html);
        Assert.Contains("aria-sort", html);
        Assert.Contains("data-value=\"948555769\"", html);
        Assert.Contains("1,986,521,597", html); // total power, exact
        Assert.Contains("href=\"/players/134423818\"", html);
    }

    [Fact]
    public async Task Compare_with_no_valid_ids_shows_validation_and_makes_no_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/compare?ids=abc%2C%2312");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Paste at least one governor ID", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_with_pending_players_lists_them_and_reloads()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Result = new(
            MightPulseStatus.Ok,
            TestFixtures.Load<PlayersBatchDto>("players_batch.json") with
            {
                Pending = [System.Text.Json.JsonDocument.Parse("55555555").RootElement.Clone()],
                RetryAfter = 4,
            }
        );
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/players/compare?ids=134423818,55555555");

        Assert.Contains("<meta name=\"retry-after\" content=\"4\"", html);
        Assert.Contains("55555555", html);
    }

    [Fact]
    public async Task Profile_with_alliance_but_no_kingdom_shows_the_tag_as_plain_text()
    {
        var fake = new FakeMightPulseClient();
        var dto = FullPlayer();
        fake.Player.Returns(dto with { Player = dto.Player! with { Kid = null } });
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/players/" + dto.Player!.GovernorId);

        Assert.Contains("[ULU]", html);
        Assert.DoesNotContain("href=\"/alliances/", html);
    }
}
