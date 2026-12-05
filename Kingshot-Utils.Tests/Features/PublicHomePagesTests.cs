using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// Home, KvK and the events pages on the shared components: none of the old markup is left on them, the forms they offer keep
/// their field names and submit, and the stats read as stats in both languages.
/// </summary>
public class PublicHomePagesTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static FakeMightPulseClient Fake()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        fake.Events.Returns(
            new KingdomEventsDto
            {
                Kid = 1241,
                Categories =
                [
                    new EventCategoryDto
                    {
                        Name = "Battle",
                        Events = [new KingdomEventDto { Name = "Bear Hunt", BeginTs = 1793000000, EndTs = 1793086400 }],
                    },
                ],
            }
        );
        return fake;
    }

    private static Task ConfigureHome(SiteFactory f) =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 1241, HomeAllianceTag = "NAM" });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    /// <summary>Classes and parts of the old look that no page in this group may carry any more.</summary>
    private static readonly string[] OldMarkup =
    [
        "section-head", "class=\"panel", " panel ", "home-card", "home-stat", "home-block", "home-more", "btn btn-primary", "form-control",
        "form-label", "class=\"field-error", "data-table", "stat-strip", "board-picker", "class=\"lede\"",
    ];

    // /kvk goes to the home kingdom's page once one is set, so it is read on a site without one. The /events hub shows the game
    // calendar, a shared view component that still has its own panel markup (not part of this group).
    [Theory]
    [InlineData("/", "en", true)]
    [InlineData("/", "ar", true)]
    [InlineData("/", "en", false)]
    [InlineData("/kvk", "en", false)]
    [InlineData("/kvk", "ar", false)]
    [InlineData("/kvk/1241", "en", true)]
    [InlineData("/kvk/1241", "ar", true)]
    [InlineData("/kvk/matchups", "en", true)]
    [InlineData("/kvk/matchups?kid=abc", "en", true)]
    [InlineData("/events", "en", true)]
    [InlineData("/events/1241", "en", true)]
    [InlineData("/events/1241", "ar", true)]
    public async Task These_pages_carry_none_of_the_old_markup(string url, string culture, bool homeSet)
    {
        using var f = FactoryWith(Fake());
        if (homeSet)
            await ConfigureHome(f);

        var (status, html) = await GetAsync(f, url, culture);

        Assert.Equal(HttpStatusCode.OK, status);
        // The two shared forms these pages include (the alliance name search, the kingdom go form) belong to another group.
        var sharedForms = (url == "/" && !homeSet) || url == "/events";
        string[] sharedFormMarkup = ["form-control", "form-label", "btn btn-primary", "class=\"field-error"];
        foreach (var old in OldMarkup.Where(o => !(sharedForms && sharedFormMarkup.Contains(o)) && (url != "/events" || o != "class=\"panel")))
            Assert.DoesNotContain(old, html);
        Assert.Equal(1, Regex.Matches(html, "<h1[ >]").Count);
    }

    [Fact]
    public async Task Unconfigured_home_search_forms_keep_their_field_names()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var (_, html) = await GetAsync(f, "/");

        var player = RenderedForm.One(html, "/players/lookup");
        Assert.Equal("get", player.Method);
        Assert.Equal(["id"], player.Offered);

        var alliance = RenderedForm.One(html, "/alliances/lookup");
        Assert.Equal(["kid", "tag"], alliance.Offered);

        var kingdom = RenderedForm.One(html, "/kingdoms/go");
        Assert.Equal(["kid"], kingdom.Offered);

        // The player search keeps the hooks the suggestions script reads: the field's suggest url and the row it anchors under.
        Assert.Matches("<div class=\"kc-find-row id-form-row\">\\s*<input[^>]*data-suggest-url=\"/players/suggest\"", html);
        foreach (var label in new[] { "home-player", "home-alliance-kid", "home-alliance-tag", "home-kingdom" })
            Assert.Contains($"for=\"{label}\"", html);
    }

    [Fact]
    public async Task Sidebar_search_on_a_configured_home_keeps_its_field_and_button()
    {
        using var f = FactoryWith(Fake());
        await ConfigureHome(f);
        var (_, html) = await GetAsync(f, "/");

        var form = RenderedForm.One(html, "/players/lookup");
        Assert.Equal(["id"], form.Offered);
        Assert.Contains("id=\"home-find\"", html);
        Assert.Contains("data-suggest-url=\"/players/suggest\"", html);
    }

    [Fact]
    public async Task Kvk_forms_submit_what_they_offer()
    {
        using var f = FactoryWith(Fake());
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var go = RenderedForm.One(await client.GetStringAsync("/kvk"), "/kvk/go");
        Assert.Equal(["kid"], go.Offered);
        var sent = await client.GetAsync($"{go.Action}?kid=1241");
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Equal("/kvk/1241", sent.Headers.Location!.OriginalString);

        var filter = RenderedForm.One(await client.GetStringAsync("/kvk/matchups"), "/kvk/matchups");
        Assert.Equal("get", filter.Method);
        Assert.Equal(["kid"], filter.Offered);
        var filtered = await client.GetStringAsync("/kvk/matchups?kid=1241");
        Assert.Contains("data-pair=", filtered);
        Assert.Contains("href=\"/kvk/matchups\"", filtered); // the clear link only shows while filtered
    }

    [Fact]
    public async Task A_bad_kingdom_number_is_a_field_error_on_the_field()
    {
        using var f = FactoryWith(Fake());
        var (_, bad) = await GetAsync(f, "/kvk/matchups?kid=abc");
        Assert.Matches("<input[^>]*id=\"matchup-kid\"[^>]*aria-describedby=\"matchup-kid-error\"[^>]*aria-invalid=\"true\"", bad);
        Assert.Matches("<form[^>]*data-validation=\"KingdomGo\"", bad);
        Assert.Contains("<p class=\"k-field-error\" id=\"matchup-kid-error\">", bad);

        var (_, go) = await GetAsync(f, "/kvk/go?kid=abc");
        Assert.Matches("<form[^>]*data-validation=\"KingdomGo\"", go);
        Assert.Matches("<input[^>]*id=\"kvk-go-kid\"[^>]*aria-describedby=\"kvk-go-kid-error\"[^>]*aria-invalid=\"true\"", go);
        Assert.Contains("<p class=\"k-field-error\" id=\"kvk-go-kid-error\">", go);
    }

    [Fact]
    public async Task Kvk_head_to_head_is_one_fold_without_a_second_box_inside()
    {
        using var f = FactoryWith(Fake());
        var (_, html) = await GetAsync(f, "/kvk/1241");
        var fold = Regex.Match(html, "<details[^>]*id=\"head-to-head\".*?</details>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(fold);
        Assert.Contains("class=\"k-fold-count\"", fold);
        Assert.Equal(6, Regex.Matches(fold, "data-h2h=\"").Count);
        Assert.DoesNotContain("k-card", fold);
    }

    [Fact]
    public async Task Configured_home_stats_are_stats_with_their_ranks_beside_the_number()
    {
        using var f = FactoryWith(Fake());
        await ConfigureHome(f);
        var (_, html) = await GetAsync(f, "/");

        var alliance = Regex.Match(html, "<section data-section=\"alliance\".*?</section>", RegexOptions.Singleline).Value;
        Assert.Contains("<dl class=\"kc-stats\">", alliance);
        Assert.Equal(3, Regex.Matches(alliance, "class=\"kc-stat\"").Count);
        Assert.Contains("kc-stat-note", alliance);
        Assert.Contains("data-stat=\"power-gain\"", alliance);
        Assert.Contains("role=\"meter\"", alliance); // the member count meter is still there
        Assert.Contains("class=\"kc-home-foot\"", alliance);

        var kingdom = Regex.Match(html, "<section data-section=\"kingdom\".*?</section>", RegexOptions.Singleline).Value;
        Assert.Equal(3, Regex.Matches(kingdom, "class=\"kc-stat\"").Count);
        Assert.Contains("href=\"/kingdoms/1241\"", kingdom);
        Assert.Contains("href=\"/alliances/1241/NAM\"", alliance);
    }

    [Fact]
    public async Task The_events_of_a_kingdom_are_a_table_with_a_sortable_head_and_a_label_on_each_cell()
    {
        using var f = FactoryWith(Fake());
        var (_, html) = await GetAsync(f, "/events/1241");

        var table = Regex.Match(html, "<table class=\"kc-table\" data-sortable.*?</table>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(table);
        Assert.Equal(3, Regex.Matches(table, "<th[^>]*data-sort=\"text\"").Count);
        var row = Regex.Match(table, "<tr[^>]*data-event>.*?</tr>", RegexOptions.Singleline).Value;
        Assert.Contains("data-label=\"Event\"", row);
        Assert.Contains("data-label=\"Starts\"", row);
        Assert.Contains("data-label=\"Ends\"", row);
        Assert.Matches("data-label=\"Starts\" data-value=\"[^\"]+\"", row); // sorts by the time, not by how it is written
        Assert.Equal(2, Regex.Matches(row, "<time data-local=").Count);
    }

    [Fact]
    public async Task Arabic_events_table_labels_its_cells_in_arabic()
    {
        using var f = FactoryWith(Fake());
        var (_, html) = await GetAsync(f, "/events/1241", "ar");
        Assert.Contains("data-label=\"الفعالية\"", html);
        Assert.Contains("data-label=\"تبدأ\"", html);
        Assert.Contains("data-label=\"تنتهي\"", html);
    }

    [Fact]
    public async Task An_empty_feed_and_an_empty_matchup_filter_use_the_empty_state()
    {
        using var f = FactoryWith(Fake());
        await ConfigureHome(f);
        var (_, home) = await GetAsync(f, "/");
        Assert.Matches("<div data-feed-empty>\\s*<div class=\"kc-empty\" data-empty>", home);

        var absent = Enumerable.Range(1, 9999).First(k => TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json").Matchups!.All(m => m.Kingdom != k && m.Opponent != k));
        var (_, none) = await GetAsync(f, $"/kvk/matchups?kid={absent}");
        Assert.Matches("<div data-kvk-nopair>\\s*<div class=\"k-empty\">", none);
    }
}
