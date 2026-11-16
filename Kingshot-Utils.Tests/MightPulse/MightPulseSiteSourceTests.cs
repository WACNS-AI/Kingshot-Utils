using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class MightPulseSiteSourceTests
{
    private const string Base = "https://mightpulse.com";
    private const string Search = Base + "/api/search?q=10101166&limit=10&live=0";
    private const string Profile = Base + "/api/players/2648884";
    private const string Alliance = Base + "/api/alliances/lookup?kid=1&slug=KOR";
    private const string Kvk = Base + "/api/kvk/scores/1";
    private const string Robots = Base + "/robots.txt";

    private sealed class Settings(SiteSettings s) : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = s;

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    // Each clock read moves a minute on, so the pacer never has to wait in these tests.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 16, 16, 0, 0, TimeSpan.Zero))
    {
        AutoAdvanceAmount = TimeSpan.FromMinutes(1),
    };
    private readonly RoutingHttpHandler _http = new();
    private readonly Settings _settings = new(new SiteSettings());

    private MightPulseSiteSource Source() => new(new Factory(_http), _settings, _time);

    private RoutingHttpHandler Json(string url, string fixture) =>
        _http.On(url, HttpStatusCode.OK, TestFixtures.Read(fixture), "application/json");

    private static PlayerResource Governor(string id) => new(id, PlayerIdType.GovernorId);

    [Fact]
    public async Task Player_by_governor_id_is_found_by_search_then_read_from_the_profile()
    {
        Json(Search, "site_search.json");
        Json(Profile, "site_player.json");

        var r = await Source().TryGetAsync<PlayerDto>(Governor("10101166"), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Equal(10101166, r.Value!.GovernorId);
        Assert.Equal(1794820258, r.DataTime!.Value.ToUnixTimeSeconds());
        Assert.Equal(1, _http.CountFor(Search));
        Assert.Equal(1, _http.CountFor(Profile));
        Assert.All(_http.Requests, q => Assert.Equal("KingshotUtils/1.0 (alliance gift-code helper)", q.Headers.UserAgent.ToString()));
    }

    [Fact]
    public async Task Player_by_uid_reads_the_profile_directly()
    {
        Json(Profile, "site_player.json");

        var r = await Source().TryGetAsync<PlayerDto>(new PlayerResource("2648884", PlayerIdType.Uid), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Equal(0, _http.CountFor(Search));
    }

    [Fact]
    public async Task Player_the_site_has_not_indexed_is_reported_without_reading_a_profile()
    {
        _http.On(
            Base + "/api/search?q=999999999&limit=10&live=0",
            HttpStatusCode.OK,
            TestFixtures.Read("site_search_nomatch.json"),
            "application/json"
        );

        var r = await Source().TryGetAsync<PlayerDto>(Governor("999999999"), CancellationToken.None);

        Assert.Equal(SiteOutcome.NotIndexed, r.Outcome);
        Assert.Null(r.Value);
        Assert.DoesNotContain(_http.Requests, q => q.RequestUri!.AbsolutePath.StartsWith("/api/players/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Alliance_is_read_by_kingdom_and_tag()
    {
        Json(Alliance, "site_alliance.json");

        var r = await Source().TryGetAsync<AllianceDto>(new AllianceResource(1, "KOR"), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Equal("KOR", r.Value!.Tag);
        Assert.Equal(1794834173, r.DataTime!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task Kvk_scores_are_read_with_their_updated_time()
    {
        Json(Kvk, "site_kvk_scores.json");

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Equal(118, r.Value!.Opponent);
        Assert.Equal(r.Value.UpdatedAt, r.DataTime);
    }

    [Fact]
    public async Task Switched_off_makes_no_request()
    {
        _settings.Current = new SiteSettings { SiteSourceEnabled = false };
        Json(Kvk, "site_kvk_scores.json");

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Skipped, r.Outcome);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task A_kind_left_out_of_the_list_makes_no_request()
    {
        _settings.Current = new SiteSettings { SiteSourceKinds = ["player"] };
        Json(Kvk, "site_kvk_scores.json");

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Skipped, r.Outcome);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Things_the_site_cannot_answer_are_skipped()
    {
        var r = await Source().TryGetAsync<KingdomDetailDto>(new KingdomResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Skipped, r.Outcome);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Refusals_are_reported_every_time_and_never_pause_the_source()
    {
        _http.On(Kvk, HttpStatusCode.Forbidden, "<html>blocked</html>");
        var source = Source();

        for (var i = 0; i < 8; i++)
            Assert.Equal(
                "site_http_403",
                (await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None)).Outcome
            );

        Assert.Equal(8, _http.CountFor(Kvk));
    }

    [Fact]
    public async Task A_challenge_page_instead_of_json_is_unreadable()
    {
        _http.On(Kvk, HttpStatusCode.OK, "<html><body>Just a moment...</body></html>");

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Unreadable, r.Outcome);
    }

    [Fact]
    public async Task A_network_failure_is_reported()
    {
        _http.Throws(Kvk, new HttpRequestException("down"));

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Network, r.Outcome);
    }

    [Fact]
    public async Task Robots_disallow_is_obeyed_and_robots_is_read_once()
    {
        _http.On(Robots, HttpStatusCode.OK, "User-agent: *\nDisallow: /api/kvk/\n", "text/plain");
        Json(Kvk, "site_kvk_scores.json");
        var source = Source();

        var first = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);
        var second = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Robots, first.Outcome);
        Assert.Equal(SiteOutcome.Robots, second.Outcome);
        Assert.Equal(0, _http.CountFor(Kvk));
        Assert.Equal(1, _http.CountFor(Robots));
    }

    [Fact]
    public async Task Robots_is_not_read_when_the_owner_turns_it_off()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.On(Robots, HttpStatusCode.OK, "User-agent: *\nDisallow: /\n", "text/plain");
        Json(Kvk, "site_kvk_scores.json");

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Equal(0, _http.CountFor(Robots));
    }

    [Fact]
    public async Task A_read_that_would_queue_longer_than_the_limit_is_busy_and_makes_no_request()
    {
        // A clock that stands still: 1 request a minute means the second read would wait 60 s for its turn.
        var still = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 16, 0, 0, TimeSpan.Zero));
        _settings.Current = new SiteSettings
        {
            SiteSourcePerMinute = 1,
            SiteSourceMaxWaitSeconds = 5,
            SiteSourceRespectRobots = false,
        };
        Json(Kvk, "site_kvk_scores.json");
        var source = new MightPulseSiteSource(new Factory(_http), _settings, still);

        var first = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);
        var second = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, first.Outcome);
        Assert.Equal(SiteOutcome.Busy, second.Outcome);
        Assert.Equal(1, _http.CountFor(Kvk));

        still.Advance(TimeSpan.FromSeconds(56)); // within 5 s of its turn: it waits instead
        var third = source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);
        still.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(SiteOutcome.Ok, (await third).Outcome);
    }

    [Fact]
    public async Task The_owner_can_point_it_at_another_address()
    {
        _settings.Current = new SiteSettings { SiteSourceBaseUrl = "https://www.mightpulse.com/" };
        _http.On(
            "https://www.mightpulse.com/api/kvk/scores/1",
            HttpStatusCode.OK,
            TestFixtures.Read("site_kvk_scores.json"),
            "application/json"
        );

        var r = await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
    }
}
