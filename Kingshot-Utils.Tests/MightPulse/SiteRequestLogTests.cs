using Kingshot_Utils.Paging;
using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>Every website request is in the website log with its address, user agent, status code, timing and response.</summary>
public class SiteRequestLogTests : IClassFixture<SiteFactory>
{
    private const string Base = "https://mightpulse.com";
    private const string Search = Base + "/api/search?q=10101166&limit=10&live=0";
    private const string Profile = Base + "/api/players/2648884";
    private const string Kvk = Base + "/api/kvk/scores/1";
    private const string Robots = Base + "/robots.txt";
    private static readonly KvkScoresResource KvkOne = new(1);

    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = new();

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

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero))
    {
        AutoAdvanceAmount = TimeSpan.FromMinutes(1),
    };
    private readonly RoutingHttpHandler _http = new();
    private readonly FakeSettings _settings = new();
    private readonly SiteRequestLog _log;

    public SiteRequestLogTests(SiteFactory site)
    {
        var db = site.Services.GetRequiredService<IMySqlDb>();
        db.ExecuteAsync("DELETE FROM site_requests").GetAwaiter().GetResult();
        _log = new SiteRequestLog(db, _settings, _time);
    }

    private MightPulseSiteSource Source() => new(new Factory(_http), _settings, _time, requestLog: _log);

    private async Task<IReadOnlyList<SiteRequest>> Logged(SiteRequestFilter? filter = null)
    {
        var (rows, _) = await _log.SearchAsync(filter ?? new SiteRequestFilter(), KeysetRequest.FirstPage(50), CancellationToken.None);
        // The list leaves headers and body out; read each in full, oldest first.
        var full = new List<SiteRequest>();
        foreach (var r in rows.Reverse())
            full.Add((await _log.GetAsync(r.Id, CancellationToken.None))!);
        return full;
    }

    [Fact]
    public async Task A_player_lookup_logs_robots_search_and_profile_with_address_agent_status_and_body()
    {
        _http.On(Search, HttpStatusCode.OK, TestFixtures.Read("site_search.json"), "application/json");
        _http.On(Profile, HttpStatusCode.OK, TestFixtures.Read("site_player.json"), "application/json");

        await Source().TryGetAsync<PlayerDto>(new PlayerResource("10101166", PlayerIdType.GovernorId), CancellationToken.None);

        var rows = await Logged();
        Assert.Equal([SiteRequestStep.Robots, SiteRequestStep.Search, SiteRequestStep.Read], rows.Select(r => r.Step));
        Assert.Equal([Robots, Search, Profile], rows.Select(r => r.Url));
        Assert.Equal([SiteOutcome.Http(404), SiteOutcome.Ok, SiteOutcome.Ok], rows.Select(r => r.Outcome));
        Assert.Equal([404, 200, 200], rows.Select(r => r.StatusCode ?? 0));
        Assert.All(rows, r => Assert.Equal(MightPulseSiteSource.UserAgent, r.UserAgent));
        Assert.All(rows, r => Assert.Equal("GET", r.Method));
        Assert.All(rows, r => Assert.Equal(ApiCallSource.Visitor, r.Source));
        Assert.All(rows, r => Assert.Equal("player:governor:10101166", r.ResourceKey));
        var profile = rows[2];
        Assert.Equal("OK", profile.Reason);
        Assert.StartsWith("application/json", profile.ContentType);
        Assert.Contains("Content-Type: application/json", profile.ResponseHeaders);
        Assert.True(profile.ResponseBytes > 0);
        Assert.StartsWith("{", profile.BodySample);
        Assert.True(profile.BodySample!.Length <= 2000);
    }

    [Fact]
    public async Task A_refusal_keeps_its_status_code_reason_and_page()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.On(Kvk, HttpStatusCode.Forbidden, "<html>blocked</html>");

        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        var r = Assert.Single(await Logged());
        Assert.Equal(SiteOutcome.Http(403), r.Outcome);
        Assert.Equal(403, r.StatusCode);
        Assert.Equal("Forbidden", r.Reason);
        Assert.Equal("<html>blocked</html>", r.BodySample);
        Assert.Equal("kvkscores:1", r.ResourceKey);
    }

    [Fact]
    public async Task A_200_that_is_not_the_expected_json_is_logged_as_unreadable()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.On(Kvk, HttpStatusCode.OK, "<html><body>Just a moment...</body></html>");

        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        var r = Assert.Single(await Logged());
        Assert.Equal(SiteOutcome.Unreadable, r.Outcome);
        Assert.Equal(200, r.StatusCode);
        Assert.Contains("Just a moment", r.BodySample);
    }

    [Fact]
    public async Task A_network_failure_keeps_the_error()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.Throws(Kvk, new HttpRequestException("down"));

        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        var r = Assert.Single(await Logged());
        Assert.Equal(SiteOutcome.Network, r.Outcome);
        Assert.Null(r.StatusCode);
        Assert.Equal("HttpRequestException: down", r.Error);
    }

    [Fact]
    public async Task A_read_robots_txt_forbids_is_logged_though_nothing_was_sent()
    {
        _http.On(Robots, HttpStatusCode.OK, "User-agent: *\nDisallow: /api/kvk/\n", "text/plain");

        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        var rows = await Logged();
        Assert.Equal(2, rows.Count);
        Assert.Equal((SiteRequestStep.Robots, SiteOutcome.Ok, (int?)200), (rows[0].Step, rows[0].Outcome, rows[0].StatusCode));
        Assert.Contains("Disallow: /api/kvk/", rows[0].BodySample);
        Assert.Equal((SiteRequestStep.Read, SiteOutcome.Robots, (int?)null), (rows[1].Step, rows[1].Outcome, rows[1].StatusCode));
        Assert.Equal(Kvk, rows[1].Url);
        Assert.Contains("robots.txt", rows[1].Reason);
        Assert.Equal(0, _http.CountFor(Kvk));
    }

    [Fact]
    public async Task A_read_held_back_by_the_per_minute_limit_is_logged_as_busy_with_its_wait()
    {
        _settings.Current = new SiteSettings
        {
            SiteSourceRespectRobots = false,
            SiteSourcePerMinute = 1,
            SiteSourceMaxWaitSeconds = 5,
        };
        _http.On(Kvk, HttpStatusCode.OK, TestFixtures.Read("site_kvk_scores.json"), "application/json");
        var still = new FakeTimeProvider(new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero));
        var source = new MightPulseSiteSource(new Factory(_http), _settings, still, requestLog: _log);

        await source.TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);
        await source.TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        var rows = await Logged();
        Assert.Equal([SiteOutcome.Ok, SiteOutcome.Busy], rows.Select(r => r.Outcome));
        Assert.Equal(60_000, rows[1].WaitMs);
        Assert.Null(rows[1].StatusCode);
        Assert.Contains("5 s", rows[1].Reason);
    }

    [Fact]
    public async Task Who_asked_is_recorded()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.On(Kvk, HttpStatusCode.OK, TestFixtures.Read("site_kvk_scores.json"), "application/json");

        using (ApiCallSource.Use(ApiCallSource.Crawler))
            await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        Assert.Equal(ApiCallSource.Crawler, Assert.Single(await Logged()).Source);
    }

    [Fact]
    public async Task The_body_sample_follows_the_owner_setting()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false, SiteRequestLogBodyChars = 6 };
        _http.On(Kvk, HttpStatusCode.Forbidden, "<html>blocked</html>");
        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);
        Assert.Equal("<html>", Assert.Single(await Logged()).BodySample);

        _settings.Current = _settings.Current with { SiteRequestLogBodyChars = 0 };
        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);
        Assert.Null((await Logged())[1].BodySample);
    }

    [Fact]
    public async Task Switched_off_records_nothing_but_the_read_still_happens()
    {
        _settings.Current = new SiteSettings { SiteRequestLogEnabled = false };
        _http.On(Kvk, HttpStatusCode.OK, TestFixtures.Read("site_kvk_scores.json"), "application/json");

        var r = await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);

        Assert.Equal(SiteOutcome.Ok, r.Outcome);
        Assert.Empty(await Logged());
    }

    [Fact]
    public async Task Filters_find_failures_by_status_code_and_text()
    {
        _settings.Current = new SiteSettings { SiteSourceRespectRobots = false };
        _http.On(Kvk, HttpStatusCode.OK, TestFixtures.Read("site_kvk_scores.json"), "application/json");
        _http.On(Base + "/api/kvk/scores/2", HttpStatusCode.TooManyRequests, "slow down");
        await Source().TryGetAsync<KvkScoresDto>(KvkOne, CancellationToken.None);
        await Source().TryGetAsync<KvkScoresDto>(new KvkScoresResource(2), CancellationToken.None);

        Assert.Equal(2, (await Logged()).Count);
        Assert.Equal(429, Assert.Single(await Logged(new SiteRequestFilter(FailuresOnly: true))).StatusCode);
        Assert.Equal(429, Assert.Single(await Logged(new SiteRequestFilter(StatusCode: 429))).StatusCode);
        Assert.Equal(Kvk, Assert.Single(await Logged(new SiteRequestFilter(Outcome: SiteOutcome.Ok))).Url);
        Assert.Equal("kvkscores:2", Assert.Single(await Logged(new SiteRequestFilter(Text: "scores/2"))).ResourceKey);
        Assert.Empty(await Logged(new SiteRequestFilter(Text: "%")));
    }
}

/// <summary>Admin → Data → Website log.</summary>
public class SiteRequestLogPageTests
{
    private static string? Loc(HttpResponseMessage r) => r.Headers.Location?.OriginalString;

    private static SiteRequest Sample(string outcome, int? code) =>
        new(
            0,
            DateTime.UtcNow,
            ApiCallSource.Visitor,
            "kvkscores:7",
            SiteRequestStep.Read,
            "GET",
            "https://mightpulse.com/api/kvk/scores/7",
            MightPulseSiteSource.UserAgent,
            outcome,
            code,
            code is null ? null : "Forbidden",
            null,
            0,
            123,
            20,
            "text/html",
            "Server: cloudflare",
            "<html>blocked & <script>x</script></html>",
            null
        );

    [Fact]
    public async Task Lists_requests_and_opens_one_with_its_headers_and_escaped_body()
    {
        using var f = new SiteFactory();
        var log = f.Services.GetRequiredService<SiteRequestLog>();
        log.Record(Sample(SiteOutcome.Http(403), 403));
        await log.FlushAsync();
        var owner = await AdminSession.SignedInAsync(f);

        var list = await (await owner.GetAsync("/admin/site-log")).Content.ReadAsStringAsync();
        Assert.Contains("data-sitelog-total=\"1\"", list);
        Assert.Contains("https://mightpulse.com/api/kvk/scores/7", list);
        Assert.Contains("site_http_403", list);
        Assert.Matches("href=\"/admin/site-log\"[^>]*aria-current=\"page\"", list);

        var id = (await log.SearchAsync(new SiteRequestFilter(), KeysetRequest.FirstPage(50), default)).Rows[0].Id;
        var detail = await (await owner.GetAsync($"/admin/site-log/{id}")).Content.ReadAsStringAsync();
        Assert.Contains(MightPulseSiteSource.UserAgent, detail);
        Assert.Contains("Server: cloudflare", detail);
        Assert.Contains("&lt;script&gt;", detail);
        Assert.DoesNotContain("<script>x</script>", detail);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/admin/site-log/999999999")).StatusCode);
    }

    [Fact]
    public async Task Filters_by_failure_and_shows_last_day_counts()
    {
        using var f = new SiteFactory();
        var log = f.Services.GetRequiredService<SiteRequestLog>();
        log.Record(Sample(SiteOutcome.Ok, 200));
        log.Record(Sample(SiteOutcome.Http(403), 403));
        await log.FlushAsync();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/site-log?failed=true")).Content.ReadAsStringAsync();
        Assert.Contains("data-sitelog-total=\"1\"", html);
        Assert.Contains("site_http_403 · 1", html);
        Assert.Contains("site · 1", html);

        // The count chips link to their outcome, HTTP failures included.
        Assert.Contains("href=\"/admin/site-log?outcome=site_http_403\"", html);
        html = await (await owner.GetAsync("/admin/site-log?outcome=site_http_403")).Content.ReadAsStringAsync();
        Assert.Contains("data-sitelog-total=\"1\"", html);
        html = await (await owner.GetAsync("/admin/site-log?outcome=site_http_4031")).Content.ReadAsStringAsync();
        Assert.Contains("data-sitelog-total=\"2\"", html);
    }

    [Fact]
    public async Task Saves_the_log_settings_and_rejects_out_of_range_values()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/site-log",
            "/admin/site-log/settings",
            new() { ["retentionDays"] = "7", ["bodyChars"] = "500" }
        );
        Assert.Equal("/admin/site-log?done=saved", Loc(res));
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.Equal((false, 7, 500), (s.SiteRequestLogEnabled, s.SiteRequestLogRetentionDays, s.SiteRequestLogBodyChars));

        res = await owner.PostFormAsync(
            "/admin/site-log",
            "/admin/site-log/settings",
            new()
            {
                ["enabled"] = "true",
                ["retentionDays"] = "7",
                ["bodyChars"] = "999999",
            }
        );
        Assert.Equal("/admin/site-log?error=range", Loc(res));
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).SiteRequestLogEnabled);
    }

    [Fact]
    public async Task Website_requests_appear_under_their_trace()
    {
        using var f = new SiteFactory();
        var log = f.Services.GetRequiredService<SiteRequestLog>();
        log.Record(Sample(SiteOutcome.Http(403), 403) with { TraceId = "0123456789abcdef0123456789abcdef" });
        await log.FlushAsync();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/trace/0123456789abcdef0123456789abcdef")).Content.ReadAsStringAsync();
        Assert.Contains("data-trace-kind=\"website\"", html);
        Assert.Contains("GET https://mightpulse.com/api/kvk/scores/7 → 403", html);
    }

    [Fact]
    public async Task Is_owner_only()
    {
        using var f = new SiteFactory();
        var anon = f.CreateClient(new() { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync("/admin/site-log")).StatusCode);
    }
}
