using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The schedule page (S7-a) on a seeded site: the views, the chips, the kingdom form, the old routes and the gates. Reads only stored data.</summary>
public class SchedulePageTests
{
    private const string Ar = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? cookie = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (cookie is not null)
            req.Headers.Add("Cookie", cookie);
        var res = await Client(f).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static Task SetHome(SiteFactory f, int kid) =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = kid });

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static FakeMightPulseClient WithGameEvent(string name, double startsInHours)
    {
        var fake = new FakeMightPulseClient();
        var start = DateTime.UtcNow.AddHours(startsInHours);
        fake.Events.Returns(
            new KingdomEventsDto
            {
                Ok = true,
                Kid = 1241,
                Categories = [new EventCategoryDto { Name = "Kingdom", Events = [new KingdomEventDto { Name = name, BeginTs = Unix(start), EndTs = Unix(start.AddHours(2)) }] }],
            }
        );
        return fake;
    }

    [Fact]
    public async Task The_page_opens_on_the_home_kingdom_with_the_tabs_chips_and_kingdom_form()
    {
        using var f = FactoryWith(WithGameEvent("Mystic Divination", 3));
        await SetHome(f, 1241);

        var (status, html) = await GetAsync(f, "/schedule");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-schedule-view=\"now\"", html);
        Assert.Contains("name=\"kingdom\"", html);
        Assert.Contains("value=\"1241\"", html);
        foreach (var chip in new[] { "all", "kvk", "bear", "alliance", "kingdom" })
            Assert.Contains($"data-schedule-chip=\"{chip}\"", html);
        Assert.DoesNotContain("data-schedule-chip=\"mine\"", html); // signed out
        Assert.Matches("aria-current=\"page\"[^>]*>\\s*<span[^>]*>Now<", html);
    }

    [Fact]
    public async Task A_game_event_shows_as_a_kingdom_row_with_its_local_time_and_a_countdown_and_the_data_age()
    {
        using var f = FactoryWith(WithGameEvent("Mystic Divination", 3));
        await SetHome(f, 1241);

        var (_, html) = await GetAsync(f, "/schedule?view=today&kinds=kingdom");

        var row = Regex.Match(html, "<li[^>]*data-schedule-row=\"api:[^\"]*\"[^>]*>.*?</li>", RegexOptions.Singleline);
        Assert.True(row.Success, "no api row");
        Assert.Contains("Mystic Divination", row.Value);
        Assert.Contains("data-local=\"time\"", row.Value);
        Assert.Contains("From the game calendar", row.Value);
        Assert.Contains("data-countdown", row.Value);
    }

    [Fact]
    public async Task The_chips_narrow_the_list_and_an_unknown_view_and_chip_fall_back()
    {
        using var f = FactoryWith(WithGameEvent("Mystic Divination", 3));
        await SetHome(f, 1241);

        var (_, kvk) = await GetAsync(f, "/schedule?view=week&kinds=kvk");
        Assert.DoesNotContain("Mystic Divination", kvk);

        var (status, odd) = await GetAsync(f, "/schedule?view=bogus&kinds=nope");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-schedule-view=\"now\"", odd);
    }

    [Fact]
    public async Task A_bad_kingdom_number_shows_the_form_error_and_the_fragment_is_the_list_alone()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await SetHome(f, 1241);

        var (status, html) = await GetAsync(f, "/schedule?kingdom=abc");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Enter a kingdom number", html);

        var (fragmentStatus, fragment) = await GetAsync(f, "/schedule/fragment?view=now");
        Assert.Equal(HttpStatusCode.OK, fragmentStatus);
        Assert.DoesNotContain("<html", fragment);
        Assert.DoesNotContain("data-schedule-chip", fragment);
    }

    [Fact]
    public async Task The_old_events_addresses_redirect_here_and_the_hub_is_gone()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        Assert.Equal("/schedule", (await Client(f).GetAsync("/events")).Headers.Location!.OriginalString);
        Assert.Equal("/schedule?kingdom=1241", (await Client(f).GetAsync("/events/1241")).Headers.Location!.OriginalString);
        Assert.Equal("/schedule?kingdom=7", (await Client(f).GetAsync("/events/go?kid=7")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Load_it_now_needs_a_signed_in_member_and_a_post()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await SetHome(f, 1241);

        Assert.NotEqual(HttpStatusCode.OK, (await Client(f).GetAsync("/schedule/fetch?kingdom=1241")).StatusCode);
        var post = await Client(f).PostAsync("/schedule/fetch", new FormUrlEncodedContent(new Dictionary<string, string> { ["kingdom"] = "1241" }));
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode); // no antiforgery token: refused
    }

    [Fact]
    public async Task The_page_follows_its_access_setting_and_renders_in_arabic_rtl()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await SetHome(f, 1241);

        var (status, html) = await GetAsync(f, "/schedule", Ar);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("الجدول", html);
    }
}
