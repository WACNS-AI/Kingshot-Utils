using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>
/// A visitor's page does not make the outside fetch itself: it hands the miss to the visitor lane and waits within the page's
/// budget. Time is the fake clock and "within the budget" is shown by what happened (the page answered while the outside call was
/// still held), never by a stopwatch.
/// </summary>
public class PageWaitTests
{
    private const string Id = "183828662";
    private const string Page = "/players/" + Id;
    private static readonly string PlayerKey = new PlayerResource(Id, PlayerIdType.GovernorId).Key;
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public FakeMightPulseClientFactory Factory { get; }
        public FakeTimeProvider Clock { get; } = new(Start);
        public SiteFactory Site { get; }
        public HttpClient Http { get; }

        public Env(bool withKey = true, Func<SiteSettings, SiteSettings>? settings = null)
        {
            Factory = new FakeMightPulseClientFactory(Fake);
            var keys = withKey ? new FakeApiKeyStore().Add(1) : new FakeApiKeyStore();
            Site = new SiteFactory().ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(Factory);
                s.AddSingleton<IApiKeyStore>(keys);
                s.AddSingleton<TimeProvider>(Clock);
            });
            var service = Site.Services.GetRequiredService<ISiteSettingsService>();
            var current = service.GetAsync().GetAwaiter().GetResult() with { LiveWaitSeconds = 1 };
            service.SaveAsync(settings?.Invoke(current) ?? current).GetAwaiter().GetResult();
            Http = Site.CreateClient(new() { AllowAutoRedirect = false });
            Fake.Player.Result = TestFixtures.Load<PlayerDto>("player_full.json") is { } dto
                ? new MightPulseResult<PlayerDto>(MightPulseStatus.Ok, dto)
                : new(MightPulseStatus.NotFound);
        }

        public VisitorFetchLane Lane => Site.Services.GetRequiredService<VisitorFetchLane>();

        public Task<HttpResponseMessage> GetAsync(string url, string? userAgent = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (userAgent is not null)
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            return Http.SendAsync(request);
        }

        /// <summary>
        /// Lets the page's wait run out: once <paramref name="started"/> holds (the outside call is in flight, so nothing has spent
        /// any of the budget yet) the fake clock moves on until every request has answered.
        /// </summary>
        public async Task RunOutTheBudgetAsync(Func<bool> started, params Task[] requests)
        {
            Assert.True(await Eventually.UntilAsync(started));
            // One move past the whole budget is enough for a request that has begun its wait. A request that reaches its budget later
            // (a slow runner) gets another move, at most once every two real seconds, so the fake clock never runs on past the fetch's
            // own deadline; only Eventually's cap ends the wait.
            var lastMove = System.Diagnostics.Stopwatch.StartNew();
            var moved = false;
            Assert.True(
                await Eventually.UntilAsync(() =>
                {
                    if (requests.All(r => r.IsCompleted))
                        return true;
                    if (!moved || lastMove.Elapsed > TimeSpan.FromSeconds(2))
                    {
                        Clock.Advance(TimeSpan.FromMilliseconds(1250));
                        moved = true;
                        lastMove.Restart();
                    }

                    return false;
                }),
                "the page never gave up waiting"
            );
        }

        public void Dispose()
        {
            Http.Dispose();
            Site.Dispose();
        }
    }

    private static async Task<string> BodyAsync(Task<HttpResponseMessage> response) => await (await response).Content.ReadAsStringAsync();

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ------------------------------------------------------------------------------------------------ pages --

    [Fact]
    public async Task A_fast_answer_renders_the_page_as_today()
    {
        using var e = new Env();

        var res = await e.GetAsync(Page);
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("ManOfSteel", body);
        Assert.DoesNotContain("data-problem", body);
        Assert.Equal(1, e.Fake.Player.Calls);
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    [Fact]
    public async Task A_slow_answer_renders_the_fetching_state_within_the_budget()
    {
        using var e = new Env();
        var answer = Gate();
        e.Fake.PlayerGate = answer.Task;

        var first = e.GetAsync(Page);
        await e.RunOutTheBudgetAsync(() => e.Fake.Player.Calls > 0, first);
        var body = await BodyAsync(first);

        // The page answered while the outside call was still held: the fetch did not stop, and nothing was saved yet.
        Assert.Contains("data-problem=\"Pending\"", body);
        Assert.DoesNotContain("ManOfSteel", body);
        Assert.False(answer.Task.IsCompleted);
        Assert.True(e.Lane.InFlight(PlayerKey));

        // The answer arrives after the page gave up: the fetch carried on and was saved.
        answer.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));
        var second = await BodyAsync(e.GetAsync(Page));

        Assert.Contains("ManOfSteel", second);
        Assert.DoesNotContain("data-problem", second);
        Assert.Equal(1, e.Fake.Player.Calls);
        Assert.NotNull(await e.Site.Services.GetRequiredService<StoredResourceStore>().GetAsync(PlayerKey));
    }

    [Fact]
    public async Task Two_visitors_cause_one_outside_call()
    {
        using var e = new Env();
        var answer = Gate();
        e.Fake.PlayerGate = answer.Task;

        var one = e.GetAsync(Page);
        var two = e.GetAsync(Page);
        await e.RunOutTheBudgetAsync(() => e.Fake.Player.Calls > 0, one, two);

        Assert.Contains("data-problem=\"Pending\"", await BodyAsync(one));
        Assert.Contains("data-problem=\"Pending\"", await BodyAsync(two));
        Assert.Equal(1, e.Fake.Player.Calls);
        Assert.Equal(1, e.Lane.PendingCount);

        answer.SetResult();
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
        Assert.Equal(1, e.Fake.Player.Calls);
    }

    [Fact]
    public async Task A_visitor_at_the_cap_gets_busy_at_once_and_nothing_is_queued()
    {
        using var e = new Env(settings: s => s with { VisitorLanePerVisitor = SiteSettings.MinVisitorLanePerVisitor });
        var answer = Gate();
        e.Fake.PlayerGate = answer.Task;
        var otherId = "134423818";
        var otherKey = new PlayerResource(otherId, PlayerIdType.GovernorId).Key;

        // The same visitor's first page is waiting on its fetch, which counts against their cap of one.
        var first = e.GetAsync(Page);
        Assert.True(await Eventually.UntilAsync(() => e.Fake.Player.Calls == 1));

        // Their second page, for another player, is refused at once: no clock moves, nothing is queued, no outside call is made.
        var body = await BodyAsync(e.GetAsync("/players/" + otherId));

        Assert.Contains("data-problem=\"Unavailable\"", body);
        Assert.DoesNotContain("data-problem=\"Pending\"", body);
        Assert.False(e.Lane.InFlight(otherKey));
        Assert.Equal(1, e.Lane.PendingCount);
        Assert.Equal(1, e.Fake.Player.Calls);

        // Once the first fetch ends the visitor can fetch again.
        answer.SetResult();
        Assert.Contains("ManOfSteel", await BodyAsync(first));
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
        Assert.Contains("ManOfSteel", await BodyAsync(e.GetAsync("/players/" + otherId)));
    }

    [Fact]
    public async Task The_kvk_page_with_every_call_held_answers_while_they_are_still_held()
    {
        using var e = new Env();
        e.Fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        var held = Gate();
        e.Fake.KvkScores.Gate = held.Task;
        e.Fake.Kingdom.Gate = held.Task;

        var page = e.GetAsync("/kvk/1241");
        await e.RunOutTheBudgetAsync(() => e.Fake.KvkScores.Calls > 0, page);
        var res = await page;

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.False(held.Task.IsCompleted);
        Assert.Equal(1, e.Fake.KvkScores.Calls);
        Assert.True(e.Lane.PendingCount >= 2); // the scores and the kingdoms are all still on their way

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    [Fact]
    public async Task Kvk_asks_for_scores_and_both_kingdoms_together()
    {
        // Three workers, so the lane itself never makes the three calls wait for each other.
        using var e = new Env(settings: s => s with { VisitorLaneWorkers = 3 });
        e.Fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        e.Fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        e.Fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        var held = Gate();
        e.Fake.KvkScores.Gate = held.Task;
        e.Fake.Kingdom.Gate = held.Task;

        var page = e.GetAsync("/kvk/1241");

        // All three are in flight at the same time while every answer is still held: asked one after another, only the first
        // would have been started.
        Assert.True(await Eventually.UntilAsync(() => e.Fake.KvkScores.Calls == 1 && e.Fake.Kingdom.Calls == 2));
        Assert.False(page.IsCompleted);
        Assert.Equal(3, e.Lane.PendingCount);

        held.SetResult();
        var res = await page;
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.DoesNotContain("data-problem", body);
        Assert.Equal(1, e.Fake.KvkScores.Calls);
        Assert.Equal(2, e.Fake.Kingdom.Calls);
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    // ------------------------------------------------- a secondary resource that is still being fetched says so --

    private static Task StoreAsync(Env e, MightPulseResource resource, object dto) =>
        e.Site.Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    resource.Key,
                    JsonSerializer.Serialize(dto, MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    e.Clock.GetUtcNow(),
                    0,
                    null,
                    null
                )
            );

    private static string Noticed(string key) => $"data-fetching-key=\"{key}\"";

    private static void AssertReloadFallbacks(string body)
    {
        Assert.Contains("<meta name=\"retry-after\"", body);
        Assert.Contains("<noscript><meta http-equiv=\"refresh\"", body);
        // The page asks for the script that follows its notice: without it nothing would reload the page (the retry-after reload stands down).
        Assert.Contains("<script type=\"module\" src=\"/js/features/poller.js?v=", body);
    }

    private static readonly string RanksKey = new RanksResource(1241, "personal_power").Key;

    private async Task<Env> KingdomEnvAsync()
    {
        var e = new Env();
        e.Fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        await StoreAsync(e, new KingdomResource(1241), TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json")!);
        return e;
    }

    [Fact]
    public async Task A_kingdom_page_whose_ranks_are_still_fetching_shows_the_page_and_the_ranks_notice()
    {
        using var e = await KingdomEnvAsync();
        var held = Gate();
        e.Fake.Ranks.Gate = held.Task;

        var page = e.GetAsync("/kingdoms/1241");
        await e.RunOutTheBudgetAsync(() => e.Fake.Ranks.Calls > 0, page);
        var res = await page;
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-stat=\"power\"", body); // the page itself is there
        Assert.DoesNotContain("data-block=\"concentration\"", body);
        Assert.Contains("data-block=\"concentration-fetching\"", body);
        Assert.Contains(Noticed(RanksKey), body); // the secondary resource's key, not the kingdom's
        Assert.DoesNotContain(Noticed(new KingdomResource(1241).Key), body);
        AssertReloadFallbacks(body);
        Assert.False(held.Task.IsCompleted);

        // When the ranks arrive, the next view has the section and no notice.
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(RanksKey)));
        var filled = await BodyAsync(e.GetAsync("/kingdoms/1241"));
        Assert.Contains("data-block=\"concentration\"", filled);
        Assert.DoesNotContain("data-fetching-key", filled);
        Assert.DoesNotContain("data-problem", filled);
        Assert.DoesNotContain("<meta name=\"retry-after\"", filled);
        Assert.DoesNotContain("poller.js", filled);
    }

    [Fact]
    public async Task A_kingdom_page_with_everything_ready_has_no_fetching_notice()
    {
        using var e = await KingdomEnvAsync();

        var body = await BodyAsync(e.GetAsync("/kingdoms/1241"));

        Assert.Contains("data-block=\"concentration\"", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("data-problem", body);
        Assert.DoesNotContain("<meta name=\"retry-after\"", body);
    }

    [Fact]
    public async Task A_kingdom_page_whose_ranks_failed_for_good_just_leaves_the_section_out()
    {
        using var e = await KingdomEnvAsync();
        e.Fake.Ranks.Returns(MightPulseStatus.Unavailable);

        var body = await BodyAsync(e.GetAsync("/kingdoms/1241"));

        Assert.Contains("data-stat=\"power\"", body);
        Assert.DoesNotContain("data-block=\"concentration", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("data-problem", body);
    }

    private async Task<Env> KvkEnvAsync(bool storeScores, bool storeOpponent)
    {
        var e = new Env();
        e.Fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        e.Fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        await StoreAsync(e, new KvkResource(1241), TestFixtures.Load<KvkDto>("kvk.json")!);
        await StoreAsync(e, new KingdomResource(1241), TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json")!);
        if (storeScores)
            await StoreAsync(e, new KvkScoresResource(1241), TestFixtures.Load<KvkScoresDto>("kvk_scores.json")!);
        if (storeOpponent)
            await StoreAsync(e, new KingdomResource(1305), TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json")!);
        return e;
    }

    [Fact]
    public async Task A_kvk_page_whose_kingdom_is_still_fetching_shows_the_scores_and_the_head_to_head_notice()
    {
        using var e = await KvkEnvAsync(storeScores: true, storeOpponent: false);
        var held = Gate();
        e.Fake.Kingdom.Gate = held.Task;
        var opponentKey = new KingdomResource(1305).Key;

        var page = e.GetAsync("/kvk/1241");
        await e.RunOutTheBudgetAsync(() => e.Fake.Kingdom.Calls > 0, page);
        var res = await page;
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("kvk-side-score", body); // the matchup and its scores are there
        Assert.DoesNotContain("data-block=\"head-to-head\"", body);
        Assert.Contains("data-block=\"head-to-head-fetching\"", body);
        Assert.Contains(Noticed(opponentKey), body);
        Assert.Equal(1, Regex.Count(body, "data-fetching-key"));
        AssertReloadFallbacks(body);
        Assert.False(held.Task.IsCompleted);

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(opponentKey)));
        var filled = await BodyAsync(e.GetAsync("/kvk/1241"));
        Assert.Contains("data-block=\"head-to-head\"", filled);
        Assert.DoesNotContain("data-fetching-key", filled);
        Assert.DoesNotContain("data-problem", filled);
    }

    [Fact]
    public async Task A_kvk_page_whose_scores_are_still_fetching_shows_the_matchup_and_the_scores_notice()
    {
        using var e = await KvkEnvAsync(storeScores: false, storeOpponent: true);
        var held = Gate();
        e.Fake.KvkScores.Gate = held.Task;
        var scoresKey = new KvkScoresResource(1241).Key;

        var page = e.GetAsync("/kvk/1241");
        await e.RunOutTheBudgetAsync(() => e.Fake.KvkScores.Calls > 0, page);
        var res = await page;
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-side=\"opponent\"", body);
        Assert.Contains(Noticed(scoresKey), body);
        Assert.Equal(1, Regex.Count(body, "data-fetching-key"));
        AssertReloadFallbacks(body);

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(scoresKey)));
        var filled = await BodyAsync(e.GetAsync("/kvk/1241"));
        Assert.Contains("kvk-side-score", filled);
        Assert.DoesNotContain("data-fetching-key", filled);
        Assert.DoesNotContain("data-problem", filled);
    }

    [Fact]
    public async Task A_kvk_page_with_everything_ready_has_no_fetching_notice()
    {
        using var e = await KvkEnvAsync(storeScores: true, storeOpponent: true);

        var body = await BodyAsync(e.GetAsync("/kvk/1241"));

        Assert.Contains("data-block=\"head-to-head\"", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("data-problem", body);
        Assert.DoesNotContain("data-block=\"head-to-head-fetching\"", body);
    }

    [Fact]
    public async Task A_kvk_page_whose_kingdom_failed_for_good_just_leaves_the_comparison_out()
    {
        using var e = await KvkEnvAsync(storeScores: true, storeOpponent: false);
        e.Fake.Kingdom.Returns(MightPulseStatus.NotFound);

        var body = await BodyAsync(e.GetAsync("/kvk/1241"));

        Assert.Contains("kvk-side-score", body);
        Assert.DoesNotContain("data-block=\"head-to-head", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("data-problem", body);
    }

    [Fact]
    public async Task Stored_data_is_served_without_waiting()
    {
        using var e = new Env();
        var store = e.Site.Services.GetRequiredService<StoredResourceStore>();
        var json = JsonSerializer.Serialize(TestFixtures.Load<PlayerDto>("player_full.json"), MightPulseJson.Options);
        await store.SaveAsync(new StoredCopy(PlayerKey, json, MightPulseStatus.Ok, e.Clock.GetUtcNow(), 0, null, null));
        e.Fake.PlayerGate = Gate().Task; // an outside call, if one were made, would never answer

        var body = await BodyAsync(e.GetAsync(Page));

        Assert.Contains("ManOfSteel", body);
        Assert.DoesNotContain("data-problem", body);
        Assert.Equal(0, e.Fake.TotalCalls);
        Assert.Equal(0, e.Lane.PendingCount);
    }

    [Theory]
    [InlineData("cached_only", "QuotaExhausted")]
    [InlineData("bot", "Unavailable")]
    [InlineData("no_key", "QuotaExhausted")]
    [InlineData("lane_full", "Unavailable")]
    public async Task No_fetching_state_when_a_fetch_cannot_happen(string reason, string problem)
    {
        using var e = new Env(
            withKey: reason != "no_key",
            settings: s =>
                reason switch
                {
                    "cached_only" => s with { CachedOnlyMode = true },
                    "bot" => s with { BotsMayFetchLive = false },
                    "no_key" => s with { SiteSourceEnabled = false },
                    _ => s with { VisitorLaneCapacity = SiteSettings.MinVisitorLaneCapacity },
                }
        );
        var held = Gate();
        e.Fake.PlayerGate = held.Task;
        var full = new List<string>();
        if (reason == "lane_full")
        {
            for (var n = 0; n < SiteSettings.MinVisitorLaneCapacity; n++)
            {
                var filler = new PlayerResource("9000000" + n, PlayerIdType.GovernorId);
                Assert.NotNull(
                    e.Lane.TryStart(
                        filler,
                        async (_, ct) =>
                        {
                            await held.Task.WaitAsync(ct);
                            return new MightPulseResult<object>(MightPulseStatus.Ok);
                        }
                    )
                );
                full.Add(filler.Key);
            }
        }

        var res = await e.GetAsync(Page, reason == "bot" ? "Googlebot/2.1 (+http://www.google.com/bot.html)" : null);
        var body = await res.Content.ReadAsStringAsync();

        Assert.Contains($"data-problem=\"{problem}\"", body);
        Assert.DoesNotContain("data-problem=\"Pending\"", body);
        Assert.Equal(0, e.Fake.TotalCalls); // the outside API was not called for this request
        Assert.False(e.Lane.InFlight(PlayerKey)); // and nothing was queued for it
        Assert.Equal(full.Count, e.Lane.PendingCount);
        held.SetResult();
    }

    // ------------------------------------------------------------------------------- the client, driven directly --

    /// <summary>A request in flight as the client sees it: an ambient <see cref="HttpContext"/> on this async flow.</summary>
    private static void InARequest(Env e) =>
        e.Site.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext();

    [Fact]
    public async Task Background_callers_do_not_use_the_lane()
    {
        using var e = new Env();
        InARequest(e);
        var held = Gate();
        e.Fake.PlayerGate = held.Task;
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();

        Task<MightPulseResult<PlayerDto>> call;
        using (ApiCallSource.Use(ApiCallSource.Crawler))
            call = client.GetPlayerAsync(Id, priority: CallPriority.Background);

        Assert.True(await Eventually.UntilAsync(() => e.Fake.Player.Calls == 1)); // straight to the API
        Assert.Equal(0, e.Lane.PendingCount);
        held.SetResult();
        Assert.Equal(MightPulseStatus.Ok, (await call).Status);
        Assert.Equal(0, e.Lane.PendingCount);
    }

    [Fact]
    public async Task A_call_with_no_request_does_not_use_the_lane()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.PlayerGate = held.Task;

        var call = e.Site.Services.GetRequiredService<IMightPulseClient>().GetPlayerAsync(Id);

        Assert.True(await Eventually.UntilAsync(() => e.Fake.Player.Calls == 1));
        Assert.Equal(0, e.Lane.PendingCount);
        held.SetResult();
        Assert.Equal(MightPulseStatus.Ok, (await call).Status);
    }

    [Fact]
    public async Task Three_slow_resources_share_one_budget()
    {
        using var e = new Env();
        InARequest(e);
        var held = Gate();
        e.Fake.KvkScores.Gate = held.Task;
        e.Fake.Kingdom.Gate = held.Task;
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();

        var first = client.GetKvkScoresAsync(1241);
        Assert.True(await Eventually.UntilAsync(() => e.Fake.KvkScores.Calls > 0));
        // The one second this page may wait is used up by the first resource.
        Assert.True(
            await Eventually.UntilAsync(() =>
            {
                if (!first.IsCompleted)
                    e.Clock.Advance(TimeSpan.FromSeconds(1));
                return first.IsCompleted;
            })
        );

        // The clock stands still from here: the other two get nothing more to wait with and answer at once.
        var second = client.GetKingdomAsync(1241);
        var third = client.GetKingdomAsync(1305);
        Assert.True(await Eventually.UntilAsync(() => second.IsCompleted && third.IsCompleted));

        foreach (var result in new[] { (await first).Status, (await second).Status, (await third).Status })
            Assert.Equal(MightPulseStatus.Pending, result);
        var fetching = await second;
        Assert.Equal("fetching", fetching.ErrorCode);
        Assert.Equal(TimeSpan.FromSeconds(new SiteSettings().LivePollSeconds), fetching.RetryAfter);
        Assert.Equal(new KingdomResource(1241).Key, fetching.ResourceKey);
        Assert.False(held.Task.IsCompleted);
        Assert.Equal(3, e.Lane.PendingCount);

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    [Fact]
    public async Task A_transient_answer_reaches_the_waiting_request_and_is_not_kept()
    {
        using var e = new Env();
        InARequest(e);
        e.Fake.AllianceMembers.Result = new(MightPulseStatus.Ok, new AllianceMembersDto { Members = [] }, AgeSeconds: 5);
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();
        var resource = new AllianceMembersResource(1241, "ABC");

        var result = await client.GetAllianceMembersAsync(1241, "ABC");

        Assert.Equal(MightPulseStatus.Ok, result.Status);
        Assert.NotNull(result.Value);
        Assert.Null(await e.Site.Services.GetRequiredService<StoredResourceStore>().GetAsync(resource.Key));

        // Never kept: the next view fetches again.
        await client.GetAllianceMembersAsync(1241, "ABC");
        Assert.Equal(2, e.Fake.AllianceMembers.Calls);

        // The hand-over entry does not stay in memory either.
        var cache = e.Site.Services.GetRequiredService<MightPulseCache>();
        var handOff = ResilientMightPulseClient.HandOffKey(resource.Key);
        Assert.NotNull(cache.Get<AllianceMembersDto>(handOff));
        Assert.True(
            await Eventually.UntilAsync(() =>
            {
                e.Clock.Advance(ResilientMightPulseClient.HandOffTtl);
                return cache.Get<AllianceMembersDto>(handOff) is null;
            })
        );
    }

    [Fact]
    public async Task Two_waiters_on_one_transient_fetch_both_get_the_answer()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.AllianceMembers.Gate = held.Task;
        e.Fake.AllianceMembers.Result = new(MightPulseStatus.Ok, new AllianceMembersDto { Members = [] }, AgeSeconds: 5);
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();
        var accessor = e.Site.Services.GetRequiredService<IHttpContextAccessor>();

        // Each waiter is its own request on its own async flow. A waiter takes its wait budget (stored on its request) right after it
        // has been given the shared fetch, so that mark is the signal that it has joined; the answer is held back until both have.
        var requestOne = new DefaultHttpContext();
        var requestTwo = new DefaultHttpContext();
        Task<MightPulseResult<AllianceMembersDto>> Waiter(HttpContext request) =>
            Task.Run(() =>
            {
                accessor.HttpContext = request;
                return client.GetAllianceMembersAsync(1241, "ABC");
            });
        static bool HasJoined(HttpContext request)
        {
            lock (request.Items)
                return request.Items.Count > 0;
        }

        var one = Waiter(requestOne);
        var two = Waiter(requestTwo);
        Assert.True(await Eventually.UntilAsync(() => HasJoined(requestOne) && HasJoined(requestTwo)), "both waiters joined the fetch");
        Assert.True(await Eventually.UntilAsync(() => e.Fake.AllianceMembers.Calls > 0));
        Assert.False(one.IsCompleted || two.IsCompleted); // the answer is still held while both wait
        held.SetResult();

        Assert.Equal(MightPulseStatus.Ok, (await one).Status);
        Assert.Equal(MightPulseStatus.Ok, (await two).Status);
        Assert.Equal(1, e.Fake.AllianceMembers.Calls);
    }

    [Fact]
    public async Task An_upstream_pending_keeps_its_own_retry_delay_and_is_not_the_fetching_state()
    {
        using var e = new Env();
        InARequest(e);
        e.Fake.Player.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(30), ErrorCode: "upstream_pending");
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();

        var result = await client.GetPlayerAsync(Id);

        Assert.Equal(MightPulseStatus.Pending, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(30), result.RetryAfter); // not LivePollSeconds
        Assert.Equal("upstream_pending", result.ErrorCode);
        Assert.NotEqual("fetching", result.ErrorCode);
    }

    [Fact]
    public async Task A_failed_fetch_error_code_reaches_the_waiter()
    {
        using var e = new Env();
        InARequest(e);
        e.Fake.Player.Result = new(MightPulseStatus.Unavailable, ErrorCode: "upstream_down");
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();

        var result = await client.GetPlayerAsync(Id);

        Assert.Equal(MightPulseStatus.Unavailable, result.Status);
        Assert.Equal("upstream_down", result.ErrorCode);
        Assert.Null(result.RetryAfter);
    }

    [Fact]
    public async Task A_missing_answer_is_remembered_so_the_next_view_costs_nothing()
    {
        using var e = new Env();
        InARequest(e);
        e.Fake.Player.Result = new(MightPulseStatus.NotFound);
        var client = e.Site.Services.GetRequiredService<IMightPulseClient>();

        Assert.Equal(MightPulseStatus.NotFound, (await client.GetPlayerAsync(Id)).Status);
        Assert.Equal(MightPulseStatus.NotFound, (await client.GetPlayerAsync(Id)).Status);

        Assert.Equal(1, e.Fake.Player.Calls);
    }

    // ------------------------------------------------------------------------------------- the budget itself --

    [Fact]
    public void The_budget_starts_with_the_first_call_and_only_shrinks()
    {
        var time = new FakeTimeProvider(Start);
        var http = new DefaultHttpContext();

        Assert.Equal(TimeSpan.FromSeconds(6), PageWaitBudget.Remaining(http, 6, time));
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(TimeSpan.FromSeconds(2), PageWaitBudget.Remaining(http, 6, time));
        // A later call cannot start a new budget, whatever value it is given.
        Assert.Equal(TimeSpan.FromSeconds(2), PageWaitBudget.Remaining(http, 30, time));
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.Zero, PageWaitBudget.Remaining(http, 6, time));
    }

    [Fact]
    public void Each_request_has_its_own_budget_and_no_request_has_none()
    {
        var time = new FakeTimeProvider(Start);
        var one = new DefaultHttpContext();
        var two = new DefaultHttpContext();

        PageWaitBudget.Remaining(one, 6, time);
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(1), PageWaitBudget.Remaining(one, 6, time));
        Assert.Equal(TimeSpan.FromSeconds(6), PageWaitBudget.Remaining(two, 6, time));
        Assert.Equal(TimeSpan.Zero, PageWaitBudget.Remaining(null, 6, time));
    }
}
