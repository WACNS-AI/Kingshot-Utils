using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Features.GiftCodes.Controllers;
using Kingshot_Utils.Features.Refresh.Controllers;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>
/// GET /refresh/status: where a page's fetch stands, without starting or making any outside call; and the "fetching" notice a
/// page shows while the fetch runs in the background.
/// </summary>
public class RefreshStatusTests
{
    private const string Id = "183828662";
    private const string Page = "/players/" + Id;
    private static readonly string PlayerKey = new PlayerResource(Id, PlayerIdType.GovernorId).Key;

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        public SiteFactory Site { get; }
        public HttpClient Http { get; }

        public Env(int liveWaitSeconds = 1)
        {
            Site = new SiteFactory().ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(Fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
                s.AddSingleton<TimeProvider>(Clock); // a page's wait only runs out when a test moves this clock
            });
            var service = Site.Services.GetRequiredService<ISiteSettingsService>();
            service.SaveAsync(service.GetAsync().GetAwaiter().GetResult() with { LiveWaitSeconds = liveWaitSeconds }).GetAwaiter().GetResult();
            Http = Site.CreateClient(new() { AllowAutoRedirect = false });
            Fake.Player.Result = new(MightPulseStatus.Ok, TestFixtures.Load<PlayerDto>("player_full.json"));
        }

        public VisitorFetchLane Lane => Site.Services.GetRequiredService<VisitorFetchLane>();

        public async Task<(HttpResponseMessage Response, string? State)> StatusAsync(string key)
        {
            var res = await Http.GetAsync("/refresh/status?resourceKey=" + Uri.EscapeDataString(key));
            if (res.StatusCode != HttpStatusCode.OK)
                return (res, null);
            using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return (res, json.RootElement.GetProperty("state").GetString());
        }

        /// <summary>
        /// Lets the page's wait run out: once <paramref name="started"/> holds (the outside call is in flight, so nothing has spent any of
        /// the budget yet) the fake clock moves on until the request has answered. A request that reaches its budget later (a slow runner)
        /// gets another move, at most once every two real seconds, so the clock never runs on past the fetch's own deadline.
        /// </summary>
        public async Task RunOutTheBudgetAsync(Func<bool> started, Task request)
        {
            Assert.True(await Eventually.UntilAsync(started));
            var lastMove = System.Diagnostics.Stopwatch.StartNew();
            var moved = false;
            Assert.True(
                await Eventually.UntilAsync(() =>
                {
                    if (request.IsCompleted)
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

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task A_fetch_in_flight_is_pending()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.PlayerGate = held.Task;
        Assert.NotNull(e.Lane.TryStart(new PlayerResource(Id, PlayerIdType.GovernorId)));
        Assert.True(await Eventually.UntilAsync(() => e.Fake.Player.Calls > 0));

        var (res, state) = await e.StatusAsync(PlayerKey);

        Assert.Equal("pending", state);
        Assert.True(res.Headers.CacheControl?.NoStore);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));
    }

    [Fact]
    public async Task Data_in_memory_is_ready()
    {
        using var e = new Env();
        Assert.Equal(HttpStatusCode.OK, (await e.Http.GetAsync(Page)).StatusCode);
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));

        Assert.Equal("ready", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_stored_copy_alone_is_ready()
    {
        using var e = new Env();
        var store = e.Site.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(new StoredCopy(PlayerKey, "{}", MightPulseStatus.Ok, e.Clock.GetUtcNow(), 0, null, null));

        Assert.Equal("ready", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_remembered_not_found_is_notfound()
    {
        using var e = new Env();
        e.Fake.Player.Result = new(MightPulseStatus.NotFound);
        await e.Http.GetAsync(Page);
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));

        Assert.Equal("notfound", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_resource_never_seen_is_unavailable()
    {
        using var e = new Env();

        Assert.Equal("unavailable", (await e.StatusAsync("player:governor:999999999")).State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("player:governor:abc")]
    [InlineData("PLAYER:governor:183828662")]
    public async Task An_unparsable_key_is_a_bad_request(string key)
    {
        using var e = new Env();

        var (res, _) = await e.StatusAsync(key);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Status_never_calls_out()
    {
        using var e = new Env();

        foreach (var key in new[] { PlayerKey, "kingdom:1241", "kvkmatchups", "alliance:1241:abc" })
            await e.StatusAsync(key);

        Assert.Equal(0, e.Fake.TotalCalls);
        Assert.Equal(0, e.Lane.PendingCount);
    }

    [Fact]
    public async Task A_resource_the_visitor_may_not_open_is_not_found()
    {
        using var e = new Env();
        var access = e.Site.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("player.compare", "off");

        var (res, _) = await e.StatusAsync(PlayerKey);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task A_site_behind_sign_in_does_not_answer_a_guest()
    {
        using var e = new Env();
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequireSignIn = true });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/refresh/status?resourceKey=" + Uri.EscapeDataString(PlayerKey));
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        var res = await e.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public void Status_has_its_own_rate_limit_policy()
    {
        var action = typeof(RefreshController).GetMethod(nameof(RefreshController.Status))!;
        var policy = (EnableRateLimitingAttribute)Attribute.GetCustomAttribute(action, typeof(EnableRateLimitingAttribute))!;

        Assert.Equal(LiveApiRateLimiting.StatusPolicyName, policy.PolicyName);
        Assert.Equal("refresh-status", LiveApiRateLimiting.StatusPolicyName);
    }

    [Fact]
    public void The_claim_run_status_poll_uses_the_same_policy_and_not_the_search_suggestions_allowance()
    {
        var action = typeof(ClaimRunsController).GetMethod(nameof(ClaimRunsController.Status))!;
        var policy = (EnableRateLimitingAttribute)Attribute.GetCustomAttribute(action, typeof(EnableRateLimitingAttribute))!;

        Assert.Equal(LiveApiRateLimiting.StatusPolicyName, policy.PolicyName);
        Assert.NotEqual(LiveApiRateLimiting.SuggestionsPolicyName, policy.PolicyName);
    }

    [Fact]
    public async Task A_fetching_page_carries_the_key_and_poll_settings()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.PlayerGate = held.Task;

        var request = e.Http.GetAsync(Page);
        await e.RunOutTheBudgetAsync(() => e.Fake.Player.Calls > 0, request);
        var body = await (await request).Content.ReadAsStringAsync();

        Assert.Contains($"data-fetching-key=\"{PlayerKey}\"", body);
        Assert.Contains("data-poll-seconds=\"2\"", body);
        Assert.Contains("data-poll-max=\"30\"", body);
        Assert.Contains("data-unavailable-text=", body);
        Assert.Contains("data-notfound-text=", body);
        Assert.Contains("Fetching the latest data", body);
        Assert.Contains("name=\"retry-after\"", body);
        Assert.Matches(@"<noscript>\s*<meta http-equiv=""refresh"" content=""\d+"" />", body);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));
    }

    [Fact]
    public async Task A_ready_page_has_no_fetching_notice_and_no_noscript_refresh()
    {
        using var e = new Env();

        var body = await (await e.Http.GetAsync(Page)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("http-equiv=\"refresh\"", body);
        Assert.DoesNotContain("name=\"retry-after\"", body);
    }

    [Fact]
    public async Task A_pending_answer_from_the_game_api_is_not_a_fetching_notice()
    {
        using var e = new Env();
        e.Fake.Player.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7));

        var body = await (await e.Http.GetAsync(Page)).Content.ReadAsStringAsync();

        Assert.Contains("data-problem=\"Pending\"", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.Contains("name=\"retry-after\"", body);
        // The game API's own "pending" is never cached, so a reload is a new paid call: only the capped script reloads it, never no-script.
        Assert.DoesNotContain("http-equiv=\"refresh\"", body);
    }

    // ------------------------------------------------------------------------------------- access rules by key kind --

    private static async Task SetFeatureAsync(Env e, string feature, string audience) =>
        await e.Site.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(feature, audience);

    [Fact]
    public async Task A_removed_player_answers_like_a_key_the_caller_may_not_view()
    {
        using var e = new Env();
        var removals = e.Site.Services.GetRequiredService<Kingshot_Utils.Features.SitePages.PlayerRemovals>();
        var request = (await removals.RequestAsync(Id, null, "please", null)).RequestId;
        Assert.True(await removals.AcceptAsync(request, null));

        var (res, state) = await e.StatusAsync(PlayerKey);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Null(state);
    }

    [Theory]
    [InlineData("player:uid:183828662")] // no page fetches a player by uid
    [InlineData("alliancefull:1241:abc")] // the crawler's roster copy, never a page's fetch
    public async Task A_kind_of_key_no_page_fetches_is_not_allowed(string key)
    {
        using var e = new Env();

        var (res, _) = await e.StatusAsync(key);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task A_player_key_needs_the_profile_feature_and_a_compare_only_visitor_gets_the_batch_key()
    {
        using var e = new Env();
        await SetFeatureAsync(e, "player.lookup", "off");
        var batchKey = new PlayersBatchResource([Id, "134423818"]).Key;

        // The compare page polls its one batch key, never a player key, so compare alone is not enough for a player key.
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(PlayerKey)).Response.StatusCode);
        var (res, state) = await e.StatusAsync(batchKey);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("unavailable", state);
    }

    [Fact]
    public async Task A_batch_key_needs_the_compare_feature_and_holds_no_removed_player()
    {
        using var e = new Env();
        var batchKey = new PlayersBatchResource([Id, "134423818"]).Key;
        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(batchKey)).Response.StatusCode);

        var removals = e.Site.Services.GetRequiredService<Kingshot_Utils.Features.SitePages.PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync("134423818", null, "please", null)).RequestId, null));
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(batchKey)).Response.StatusCode);

        await removals.UndoAsync("134423818");
        await SetFeatureAsync(e, "player.compare", "off");
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(batchKey)).Response.StatusCode);
    }

    [Fact]
    public async Task The_kvk_scores_key_follows_the_browse_rule_not_the_matchups_feature()
    {
        using var e = new Env();
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 1241 });
        await SetFeatureAsync(e, BrowseOtherGate.Feature, "off");

        // Another kingdom's scores are out of reach even though the matchups list is open to this visitor.
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new KvkScoresResource(1250).Key)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(new KvkScoresResource(1241).Key)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(new KvkMatchupsResource().Key)).Response.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_visitor_may_poll_their_own_linked_player_without_the_profile_feature()
    {
        var fake = new FakeMightPulseClient();
        using var site = TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s => s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake)));
        var access = site.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        var me = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "status-own-player"));
        await site.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.GovernorLinkStore>().LinkAsync(me.UserId!.Value, Id);
        var url = "/refresh/status?resourceKey=";

        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(url + Uri.EscapeDataString(PlayerKey))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync(url + Uri.EscapeDataString("player:governor:134423818"))).StatusCode);
    }

    // -------------------------------------------------------------------------- the cards the Home page shows for a home --

    private static async Task SetSiteHomeAsync(Env e, int kid, string? tag)
    {
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = kid, HomeAllianceTag = tag });
    }

    private static string StatusUrl(string key) => "/refresh/status?resourceKey=" + Uri.EscapeDataString(key);

    [Fact]
    public async Task Homes_alliance_card_can_be_polled_without_the_alliance_features_and_only_that_alliance()
    {
        using var e = new Env();
        await SetSiteHomeAsync(e, 1241, "ABC");
        await SetFeatureAsync(e, "alliance.lookup", "off");
        await SetFeatureAsync(e, "alliance.compare", "off");

        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(new AllianceResource(1241, "ABC").Key)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(new AllianceResource(1241, "abc").Key)).Response.StatusCode);
        // Any other alliance is as out of reach as its own page.
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new AllianceResource(1241, "XYZ").Key)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new AllianceResource(1250, "ABC").Key)).Response.StatusCode);
    }

    [Fact]
    public async Task With_no_home_alliance_tag_there_is_no_alliance_card_to_poll()
    {
        using var e = new Env();
        await SetSiteHomeAsync(e, 1241, null);
        await SetFeatureAsync(e, "alliance.lookup", "off");
        await SetFeatureAsync(e, "alliance.compare", "off");

        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new AllianceResource(1241, "ABC").Key)).Response.StatusCode);
    }

    [Fact]
    public async Task Homes_kingdom_kvk_and_events_cards_can_be_polled_but_another_kingdoms_cannot_when_browsing_is_off()
    {
        using var e = new Env();
        await SetSiteHomeAsync(e, 1241, "ABC");
        await SetFeatureAsync(e, BrowseOtherGate.Feature, "off");

        foreach (var key in new[] { new KingdomResource(1241).Key, new KvkResource(1241).Key, new EventsResource(1241).Key })
            Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(key)).Response.StatusCode);
        foreach (var key in new[] { new KingdomResource(1250).Key, new KvkResource(1250).Key, new EventsResource(1250).Key })
            Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(key)).Response.StatusCode);
    }

    [Fact]
    public async Task A_visitors_own_home_cards_can_be_polled_and_another_visitors_cannot()
    {
        var fake = new FakeMightPulseClient();
        using var site = TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s => s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake)));
        var settings = site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 1241, HomeAllianceTag = "ABC" });
        var access = site.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("alliance.lookup", "off");
        await access.SaveAsync("alliance.compare", "off");
        await access.SaveAsync(BrowseOtherGate.Feature, "off");
        var me = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "status-own-home"));
        var other = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "status-other-home"));
        using (var scope = site.Services.CreateScope()) // the store is scoped
            await scope.ServiceProvider.GetRequiredService<Kingshot_Utils.Features.Accounts.UserHomeStore>().SetAsync(me.UserId!.Value, 1250, "QRS");

        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(StatusUrl(new AllianceResource(1250, "QRS").Key))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(StatusUrl(new KingdomResource(1250).Key))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(StatusUrl(new KvkResource(1250).Key))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync(StatusUrl(new EventsResource(1250).Key))).StatusCode);
        // The site's home is not theirs any more, and the same keys are closed to someone whose home they are not.
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync(StatusUrl(new AllianceResource(1241, "ABC").Key))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(StatusUrl(new AllianceResource(1250, "QRS").Key))).StatusCode);
    }

    [Fact]
    public async Task The_opponent_of_the_home_kingdoms_kvk_page_can_be_polled_and_no_other_kingdom_can()
    {
        using var e = new Env();
        await SetSiteHomeAsync(e, 1241, null);
        await SetFeatureAsync(e, BrowseOtherGate.Feature, "off");
        var store = e.Site.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(
            new StoredCopy(
                new KvkResource(1241).Key,
                "{\"ok\":true,\"season\":7,\"stage\":\"prep\",\"bye\":false,\"kingdom\":{\"kid\":1241,\"name\":\"A\"},\"opponent\":{\"kid\":1250,\"name\":\"B\"}}",
                MightPulseStatus.Ok,
                e.Clock.GetUtcNow(),
                0,
                null,
                null
            )
        );

        // The head-to-head on the home kingdom's KvK page waits for the opponent's kingdom, which browsing rules alone would refuse.
        Assert.Equal(HttpStatusCode.OK, (await e.StatusAsync(new KingdomResource(1250).Key)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new KingdomResource(1260).Key)).Response.StatusCode);
        // Nothing but the kingdom itself: the opponent's ranks and events stay behind the browsing rule.
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new EventsResource(1250).Key)).Response.StatusCode);
        Assert.Equal(0, e.Fake.TotalCalls);
    }

    [Fact]
    public async Task A_bye_or_a_missing_matchup_names_no_opponent()
    {
        using var e = new Env();
        await SetSiteHomeAsync(e, 1241, null);
        await SetFeatureAsync(e, BrowseOtherGate.Feature, "off");
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new KingdomResource(1250).Key)).Response.StatusCode); // nothing stored

        await e.Site.Services.GetRequiredService<StoredResourceStore>().SaveAsync(
            new StoredCopy(new KvkResource(1241).Key, "{\"ok\":true,\"bye\":true,\"kingdom\":{\"kid\":1241},\"opponent\":{\"kid\":1250}}", MightPulseStatus.Ok, e.Clock.GetUtcNow(), 0, null, null)
        );
        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(new KingdomResource(1250).Key)).Response.StatusCode);
    }

    [Fact]
    public async Task Status_checks_are_limited_per_visitor_by_the_setting()
    {
        using var e = new Env();
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { StatusPollPermitsPerMinute = SiteSettings.MinStatusPollPermitsPerMinute });

        for (var i = 0; i < SiteSettings.MinStatusPollPermitsPerMinute; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await e.StatusAsync(PlayerKey)).Response.StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await e.StatusAsync(PlayerKey)).Response.StatusCode);
    }

    // ----------------------------------------------------------------------------------------------- the transfers feed --

    private static async Task SetTransfersAsync(Env e, bool on) =>
        Assert.True((await e.Site.Services.GetRequiredService<ISettings>().SetAsync(TransferSettings.Enabled.Key, on ? "true" : "false", "test")).Ok);

    [Fact]
    public async Task A_kingdoms_transfers_key_follows_the_switch_the_feature_and_the_browse_rule()
    {
        using var e = new Env();
        var key = new KingdomTransfersResource(1501, "2026-11").Key;
        Assert.Equal("kingdomtransfers:1501:2026-11", key);
        async Task<HttpStatusCode> Code() => (await e.StatusAsync(key)).Response.StatusCode;

        Assert.Equal(HttpStatusCode.NotFound, await Code()); // the feed is off
        await SetTransfersAsync(e, true);
        Assert.Equal(HttpStatusCode.OK, await Code());

        await SetSiteHomeAsync(e, 1241, null);
        await SetFeatureAsync(e, BrowseOtherGate.Feature, "off");
        Assert.Equal(HttpStatusCode.NotFound, await Code());

        await SetFeatureAsync(e, BrowseOtherGate.Feature, "everyone");
        await SetFeatureAsync(e, "kingdom.transfers", "off");
        Assert.Equal(HttpStatusCode.NotFound, await Code());
    }

    [Theory]
    [InlineData("transfers")]
    [InlineData("transfergroup:2026-11:6")]
    public async Task The_jobs_transfer_keys_are_never_allowed(string key)
    {
        Assert.True(MightPulseResource.TryParse(key, out _));
        using var e = new Env();
        await SetTransfersAsync(e, true);

        Assert.Equal(HttpStatusCode.NotFound, (await e.StatusAsync(key)).Response.StatusCode);
    }

    [Theory]
    [InlineData(MightPulseStatus.Ok)]
    [InlineData(MightPulseStatus.NotFound)]
    public async Task A_finished_transfers_read_is_ready(MightPulseStatus answer)
    {
        using var e = new Env();
        await SetTransfersAsync(e, true);
        e.Fake.KingdomTransfers.Result = new(answer, answer == MightPulseStatus.Ok ? new KingdomTransfersDto { Ok = true } : null);
        var resource = new KingdomTransfersResource(1501, "2026-11");
        await using var scope = e.Site.Services.CreateAsyncScope();
        e.Site.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        var load = await e.Site.Services.GetRequiredService<FeedPageLoader>()
            .LoadAsync(resource, new FeedLoadRules(ApiCallSource.TransfersPage, true, 10, 10), (_, _) => Task.FromResult(true), true, default);

        Assert.Equal(FeedLoadState.Loaded, load.State);
        Assert.Equal("ready", (await e.StatusAsync(resource.Key)).State);
    }
}
