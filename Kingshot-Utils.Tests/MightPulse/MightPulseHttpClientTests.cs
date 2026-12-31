using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.MightPulse;

public class MightPulseHttpClientTests
{
    private static (MightPulseHttpClient client, FakeHttpHandler handler) Create()
    {
        var handler = new FakeHttpHandler();
        var http = new HttpClient(handler);
        var opts = Options.Create(new MightPulseOptions());
        return (new MightPulseHttpClient(http, opts, "test-key"), handler);
    }

    private static (MightPulseHttpClient client, FakeHttpHandler handler) CreateFresh()
    {
        var handler = new FakeHttpHandler();
        return (
            new MightPulseHttpClient(new HttpClient(handler), Options.Create(new MightPulseOptions()), "test-key", maxAgeSeconds: 0),
            handler
        );
    }

    [Fact]
    public async Task Force_fresh_adds_the_api_minimum_max_age_to_player_calls_only()
    {
        // MightPulse rejects max_age below 60 with a 422, so a forced refresh asks for the freshest it allows.
        var (c, h) = CreateFresh();
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1");
        h.Enqueue(HttpStatusCode.OK, "{}");
        await c.GetPlayersAsync(["1", "2"]);
        h.Enqueue(HttpStatusCode.OK, "{}");
        await c.GetKingdomAsync(5);
        Assert.Contains("&max_age=60", h.Requests[0].RequestUri!.ToString());
        Assert.Contains("&max_age=60", h.Requests[1].RequestUri!.ToString());
        Assert.DoesNotContain("max_age", h.Requests[2].RequestUri!.ToString());
    }

    [Fact]
    public async Task Max_age_is_sent_as_given_for_player_calls()
    {
        var h = new FakeHttpHandler();
        var c = new MightPulseHttpClient(new HttpClient(h), Options.Create(new MightPulseOptions()), "test-key", maxAgeSeconds: 1800);
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1");
        Assert.Contains("&max_age=1800", h.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task Max_age_and_wait_go_on_player_and_alliance_calls_only_and_wait_is_capped_at_60()
    {
        var h = new FakeHttpHandler();
        var c = new MightPulseHttpClient(
            new HttpClient(h),
            Options.Create(new MightPulseOptions()),
            "test-key",
            maxAgeSeconds: 1800,
            waitSeconds: 90
        );
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1");
        h.Enqueue(HttpStatusCode.OK, "{}");
        await c.GetPlayersAsync(["1", "2"]);
        h.Enqueue(HttpStatusCode.OK, "{}");
        await c.GetAllianceAsync(5, "AbC");
        h.Enqueue(HttpStatusCode.OK, "{}");
        await c.GetRanksAsync(5, "kills");
        for (var i = 0; i < 3; i++)
        {
            Assert.Contains("&max_age=1800", h.Requests[i].RequestUri!.ToString());
            Assert.Contains("&wait=60", h.Requests[i].RequestUri!.ToString());
        }
        Assert.DoesNotContain("wait", h.Requests[3].RequestUri!.ToString());
        Assert.DoesNotContain("max_age", h.Requests[3].RequestUri!.ToString());
    }

    [Fact]
    public async Task Alliance_members_ask_for_info_and_members_full_with_the_freshness_settings()
    {
        var h = new FakeHttpHandler();
        var c = new MightPulseHttpClient(new HttpClient(h), Options.Create(new MightPulseOptions()), "test-key", 1800, 30);
        h.Enqueue(HttpStatusCode.OK, Fixture("alliance_members_full.json"));
        var r = await c.GetAllianceMembersAsync(1241, "NAM");
        Assert.Equal(MightPulseStatus.Ok, r.Status);
        Assert.Equal(3, r.Value?.Members?.Count);
        var url = h.Requests.Single().RequestUri!.ToString();
        Assert.Contains("/alliances/1241/NAM?include=info,members_full&max_age=1800&wait=30", url);
    }

    [Fact]
    public async Task A_zero_wait_sends_none()
    {
        var h = new FakeHttpHandler();
        var c = new MightPulseHttpClient(new HttpClient(h), Options.Create(new MightPulseOptions()), "test-key", waitSeconds: 0);
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1");
        Assert.DoesNotContain("wait", h.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task An_older_copy_is_marked_update_queued_and_the_free_follow_up_is_recognised()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, """{"ok":true,"fresh":false,"refresh":"queued","retry_after":20}""");
        var first = await c.GetAllianceAsync(5, "AbC");
        Assert.True(first.UpdateQueued);
        Assert.False(first.FreeCall);
        Assert.Equal(TimeSpan.FromSeconds(20), first.RetryAfter);

        var free = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"ok":true,"fresh":true}""") };
        free.Headers.Add("X-Free-Followup", "1");
        h.Enqueue(free);
        var second = await c.GetAllianceAsync(5, "AbC");
        Assert.False(second.UpdateQueued);
        Assert.True(second.FreeCall);
    }

    [Theory]
    [InlineData("queued", true)]
    [InlineData("running", true)]
    [InlineData("cooldown", false)] // updated too recently: this copy is the answer
    [InlineData("skipped", false)]
    [InlineData("failed", false)]
    [InlineData("expired", false)]
    public async Task An_older_copy_counts_as_updating_only_while_an_update_is_on_its_way(string refresh, bool queued)
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, $$"""{"ok":true,"fresh":false,"refresh":"{{refresh}}"}""");
        var r = await c.GetAllianceAsync(5, "AbC");
        Assert.True(r.IsStale);
        Assert.Equal(queued, r.UpdateQueued);
    }

    [Fact]
    public async Task Without_force_fresh_no_max_age_is_sent()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1");
        Assert.DoesNotContain("max_age", h.Requests.Single().RequestUri!.ToString());
    }

    private static string Fixture(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));

    [Fact]
    public async Task Sends_bearer_key_and_user_agent_and_include_query()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("12345678", PlayerIncludes.All);
        var req = h.Requests.Single();
        Assert.EndsWith("/players/12345678?include=base,heroes,ranks,gov_gear", req.RequestUri!.ToString());
        Assert.Equal("Bearer test-key", req.Headers.Authorization!.ToString());
        Assert.Contains("KingshotUtils/1.0", req.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Uid_id_type_is_sent()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        await c.GetPlayerAsync("1", PlayerIncludes.Base, PlayerIdType.Uid);
        Assert.Contains("id_type=uid", h.Requests.Single().RequestUri!.Query);
    }

    [Fact]
    public async Task Alliance_tag_is_url_encoded_and_case_preserved()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("alliance_full.json"));
        await c.GetAllianceAsync(1241, "A&b Ü");
        Assert.Equal("/v1/alliances/1241/A%26b%20%C3%9C", h.Requests.Single().RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData(202, MightPulseStatus.Pending)]
    [InlineData(404, MightPulseStatus.NotFound)]
    [InlineData(403, MightPulseStatus.Forbidden)]
    [InlineData(429, MightPulseStatus.QuotaExhausted)]
    [InlineData(502, MightPulseStatus.Unavailable)]
    [InlineData(401, MightPulseStatus.Unauthorized)]
    [InlineData(400, MightPulseStatus.InvalidRequest)]
    [InlineData(422, MightPulseStatus.InvalidRequest)]
    public async Task Maps_http_status(int code, MightPulseStatus expected)
    {
        var (c, h) = Create();
        h.Enqueue((HttpStatusCode)code, "{}");
        var r = await c.GetUsageAsync();
        Assert.Equal(expected, r.Status);
        Assert.False(r.IsOk);
    }

    [Fact]
    public async Task Lookup_failed_503_maps_to_LookupFailed()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"ok\":false,\"error\":\"lookup_failed\"}");
        var r = await c.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.LookupFailed, r.Status);
        Assert.Equal("lookup_failed", r.ErrorCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "error")]
    [InlineData(HttpStatusCode.InternalServerError, "error")]
    [InlineData(HttpStatusCode.OK, "code")]
    [InlineData(HttpStatusCode.NotFound, "code")]
    public async Task Scores_unavailable_maps_to_NotFound_for_any_status(HttpStatusCode code, string field)
    {
        var (c, h) = Create();
        h.Enqueue(code, $"{{\"ok\":false,\"{field}\":\"scores_unavailable\"}}");
        var r = await c.GetKvkScoresAsync(1);
        Assert.Equal(MightPulseStatus.NotFound, r.Status);
        Assert.Equal("scores_unavailable", r.ErrorCode);
    }

    [Fact]
    public async Task Plain_503_is_Unavailable()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.ServiceUnavailable, "{}");
        Assert.Equal(MightPulseStatus.Unavailable, (await c.GetPlayerAsync("1")).Status);
    }

    [Fact]
    public async Task NotFound_carries_error_code()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.NotFound, Fixture("error_404.json"));
        var r = await c.GetPlayerAsync("1");
        Assert.Equal("player_not_found", r.ErrorCode);
    }

    [Fact]
    public async Task Retry_after_header_is_parsed()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.Accepted, "{}", r => r.Headers.TryAddWithoutValidation("Retry-After", "7"));
        var r = await c.GetPlayerAsync("1");
        Assert.Equal(TimeSpan.FromSeconds(7), r.RetryAfter);
    }

    [Fact]
    public async Task Retry_after_header_wins_over_body()
    {
        var (c, h) = Create();
        h.Enqueue(
            HttpStatusCode.TooManyRequests,
            "{\"error\":\"rate_limited\",\"retry_after\":30}",
            r => r.Headers.TryAddWithoutValidation("Retry-After", "7")
        );
        Assert.Equal(TimeSpan.FromSeconds(7), (await c.GetPlayerAsync("1")).RetryAfter);
    }

    [Fact]
    public async Task Retry_after_falls_back_to_body()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.TooManyRequests, "{\"error\":\"rate_limited\",\"retry_after\":30}");
        Assert.Equal(TimeSpan.FromSeconds(30), (await c.GetPlayerAsync("1")).RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task Pending_response_preserves_the_free_followup_flag(HttpStatusCode status)
    {
        var (c, h) = Create();
        var response = new HttpResponseMessage(status) { Content = new StringContent(Fixture("player_pending.json")) };
        response.Headers.Add(MightPulseHttpClient.FreeFollowupHeader, "1");
        h.Enqueue(response);
        var r = await c.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.Pending, r.Status);
        Assert.Equal(TimeSpan.FromSeconds(5), r.RetryAfter);
        Assert.True(r.FreeCall);
    }

    [Fact]
    public async Task Rate_limit_headers_raise_RateLimitObserved()
    {
        var (c, h) = Create();
        RateLimitSnapshot? seen = null;
        c.RateLimitObserved += s => seen = s;
        h.Enqueue(
            HttpStatusCode.OK,
            Fixture("usage.json"),
            r =>
            {
                r.Headers.TryAddWithoutValidation("X-RateLimit-Remaining-Day", "9000");
                r.Headers.TryAddWithoutValidation("X-RateLimit-Limit-Day", "10000");
                r.Headers.TryAddWithoutValidation("X-RateLimit-Remaining-Minute", "100");
            }
        );
        await c.GetUsageAsync();
        Assert.NotNull(seen);
        Assert.Equal(9000, seen!.RemainingDay);
        Assert.Equal(10000, seen.LimitDay);
        Assert.Equal(100, seen.RemainingMinute);
    }

    [Fact]
    public async Task No_rate_limit_headers_means_no_event()
    {
        var (c, h) = Create();
        var raised = false;
        c.RateLimitObserved += _ => raised = true;
        h.Enqueue(HttpStatusCode.OK, Fixture("usage.json"));
        await c.GetUsageAsync();
        Assert.False(raised);
    }

    [Fact]
    public async Task Timeout_maps_to_Unavailable()
    {
        var (c, h) = Create();
        h.EnqueueThrow(new TaskCanceledException("timeout"));
        Assert.Equal(MightPulseStatus.Unavailable, (await c.GetPlayerAsync("1")).Status);
    }

    [Fact]
    public async Task HttpRequestException_maps_to_Unavailable()
    {
        var (c, h) = Create();
        h.EnqueueThrow(new HttpRequestException("boom"));
        Assert.Equal(MightPulseStatus.Unavailable, (await c.GetPlayerAsync("1")).Status);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        var (c, h) = Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        h.EnqueueThrow(new TaskCanceledException("x", null, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.GetPlayerAsync("1", ct: cts.Token));
    }

    [Fact]
    public async Task GetPlayersAsync_rejects_more_than_50_ids()
    {
        var (c, _) = Create();
        var ids = Enumerable.Range(1, 51).Select(i => i.ToString()).ToList();
        await Assert.ThrowsAsync<ArgumentException>(() => c.GetPlayersAsync(ids));
    }

    [Fact]
    public async Task GetPlayersAsync_sends_comma_joined_ids()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("players_batch.json"));
        var r = await c.GetPlayersAsync(new[] { "1", "2", "3" });
        Assert.True(r.IsOk);
        Assert.Contains("ids=1,2,3", h.Requests.Single().RequestUri!.Query);
        Assert.NotEmpty(r.Value!.Players!);
    }

    [Fact]
    public async Task Ok_body_from_fixture_is_returned_with_age()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("player_full.json"));
        var r = await c.GetPlayerAsync("183828662", PlayerIncludes.All);
        Assert.True(r.IsOk);
        Assert.Equal(753875, r.AgeSeconds);
        Assert.True(r.IsStale);
        Assert.Equal("ManOfSteel", r.Value!.NickName);
    }

    [Fact]
    public async Task Endpoint_paths_and_types()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, Fixture("kingdoms_page.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("kingdom_boards.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("kingdom_boards.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("ranks_alliance_power.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("events.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("kvk.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("kvk_scores.json"))
            .Enqueue(HttpStatusCode.OK, Fixture("kvk_matchups.json"));
        Assert.True((await c.GetKingdomsAsync(2, 10)).IsOk);
        Assert.True((await c.GetKingdomAsync(1241)).IsOk);
        Assert.True((await c.GetKingdomAsync(1241, true)).IsOk);
        Assert.True((await c.GetRanksAsync(1241, "alliance_power", 50)).IsOk);
        Assert.True((await c.GetEventsAsync(1241)).IsOk);
        Assert.True((await c.GetKvkAsync(1241)).IsOk);
        Assert.True((await c.GetKvkScoresAsync(1241)).IsOk);
        Assert.True((await c.GetKvkMatchupsAsync()).IsOk);
        var paths = h.Requests.Select(r => r.RequestUri!.PathAndQuery).ToList();
        Assert.Equal("/v1/kingdoms?page=2&size=10", paths[0]);
        Assert.Equal("/v1/kingdoms/1241", paths[1]);
        Assert.Equal("/v1/kingdoms/1241?include=boards", paths[2]);
        Assert.Equal("/v1/kingdoms/1241/ranks?board=alliance_power&limit=50", paths[3]);
        Assert.Equal("/v1/kingdoms/1241/events", paths[4]);
        Assert.Equal("/v1/kingdoms/1241/kvk", paths[5]);
        Assert.Equal("/v1/kingdoms/1241/kvk/scores", paths[6]);
        Assert.Equal("/v1/kvk/matchups", paths[7]);
    }

    // ---- R7: hostile server values and subscribers ----

    [Theory]
    [InlineData("1e308")]
    [InlineData("99999999999999999999")]
    [InlineData("-5")]
    public async Task Absurd_retry_after_body_value_is_clamped_not_thrown(string raw)
    {
        var (c, h) = Create();
        h.Enqueue((HttpStatusCode)429, "{\"retry_after\":" + raw + "}");
        var r = await c.GetUsageAsync();
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.NotNull(r.RetryAfter);
        Assert.InRange(r.RetryAfter!.Value, TimeSpan.Zero, MightPulseHttpClient.MaxRetryAfter);
    }

    [Fact]
    public async Task Absurd_retry_after_header_is_clamped()
    {
        var (c, h) = Create();
        h.Enqueue(
            (HttpStatusCode)429,
            "{}",
            r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(int.MaxValue))
        );
        var r = await c.GetUsageAsync();
        Assert.Equal(MightPulseHttpClient.MaxRetryAfter, r.RetryAfter);
    }

    [Fact]
    public async Task Out_of_range_epoch_reset_does_not_throw()
    {
        var (c, h) = Create();
        h.Enqueue(
            HttpStatusCode.OK,
            "{}",
            r =>
            {
                r.Headers.Add("X-RateLimit-Remaining-Minute", "5");
                r.Headers.Add("X-RateLimit-Reset-Minute", "9223372036854775807");
                r.Headers.Add("X-RateLimit-Reset-Day", "-9223372036854775808");
            }
        );
        RateLimitSnapshot? seen = null;
        c.RateLimitObserved += s => seen = s;
        var res = await c.GetUsageAsync();
        Assert.True(res.IsOk);
        Assert.Equal(5, seen!.RemainingMinute);
        Assert.Null(seen.ResetMinute);
        Assert.Null(seen.ResetDay);
    }

    [Fact]
    public async Task Throwing_rate_limit_subscriber_does_not_lose_response_or_skip_others()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, "{}", r => r.Headers.Add("X-RateLimit-Remaining-Day", "7"));
        RateLimitSnapshot? seen = null;
        c.RateLimitObserved += _ => throw new InvalidOperationException("boom");
        c.RateLimitObserved += s => seen = s;
        var res = await c.GetUsageAsync();
        Assert.True(res.IsOk);
        Assert.Equal(7, seen!.RemainingDay);
    }
}
