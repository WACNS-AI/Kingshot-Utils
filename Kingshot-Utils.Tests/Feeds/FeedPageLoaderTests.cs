using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Tests.Feeds;

/// <summary>The one way a page asks a feed's source (needs MySQL): when it may, how often, and what becomes of the answer.</summary>
public sealed class FeedPageLoaderTests : IDisposable
{
    private const string Source = ApiCallSource.TransfersPage;
    private const string Bot = "Googlebot/2.1 (+http://www.google.com/bot.html)";
    private static readonly KingdomTransfersResource Resource = new(1501, "2026-11");
    private static readonly KingdomTransfersResource Other = new(1502, "2026-11");
    private static readonly FeedLoadRules Rules = new(Source, true, 100, 20);

    private readonly FeedTestSite _e = new();
    private readonly List<MightPulseResult<object>> _saved = [];

    public FeedPageLoaderTests() => _e.Fake.KingdomTransfers.Returns(new KingdomTransfersDto { Ok = true });

    public void Dispose() => _e.Dispose();

    private Task<bool> Save(MightPulseResult<object> result, CancellationToken ct)
    {
        lock (_saved)
            _saved.Add(result);
        return Task.FromResult(true); // "usable", even for a failed result: the loader must not take that on its word
    }

    private Task<FeedLoad> LoadAsync(
        FeedTestSite e,
        KingdomTransfersResource? resource = null,
        FeedLoadRules? rules = null,
        Func<MightPulseResult<object>, CancellationToken, Task<bool>>? save = null,
        bool wait = true,
        string ip = "10.0.0.1",
        string? userAgent = null,
        bool owner = false,
        CancellationToken ct = default
    ) =>
        e.InRequestAsync(
            (_, _) => e.Get<FeedPageLoader>().LoadAsync(resource ?? Resource, rules ?? Rules, save ?? Save, wait, ct),
            ip,
            userAgent,
            owner
        );

    private Task<FeedLoad> Load(
        KingdomTransfersResource? resource = null,
        FeedLoadRules? rules = null,
        Func<MightPulseResult<object>, CancellationToken, Task<bool>>? save = null,
        bool wait = true,
        string ip = "10.0.0.1",
        string? userAgent = null,
        bool owner = false,
        CancellationToken ct = default
    ) => LoadAsync(_e, resource, rules, save, wait, ip, userAgent, owner, ct);

    /// <summary>
    /// A second view that is known to be waiting for a read already running when this returns: a view takes its page's wait only
    /// after it has joined or started one.
    /// </summary>
    private async Task<Task<FeedLoad>> JoinAsync(
        FeedLoadRules? rules = null,
        Func<MightPulseResult<object>, CancellationToken, Task<bool>>? save = null
    )
    {
        HttpContext? request = null;
        var load = _e.InRequestAsync(
            (_, http) =>
            {
                request = http;
                return _e.Get<FeedPageLoader>().LoadAsync(Resource, rules ?? Rules, save ?? Save, true, default);
            },
            "10.0.0.2"
        );
        Assert.True(
            await Eventually.UntilAsync(() =>
            {
                if (request is null)
                    return false;
                lock (request.Items)
                    return request.Items.Values.Any(v => v?.GetType().DeclaringType == typeof(PageWaitBudget));
            })
        );
        return load;
    }

    private void Refused(FeedLoad load, string reason)
    {
        Assert.Equal(FeedLoadState.Refused, load.State);
        Assert.Equal(reason, load.Reason);
        Assert.Equal(0, _e.Fake.TotalCalls);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task A_stored_data_only_view_causes_nothing()
    {
        using var stored = StoredOnly.Use();

        Refused(await Load(), "stored_only");
    }

    [Fact]
    public async Task A_bot_causes_nothing_unless_bots_may_fetch()
    {
        Refused(await Load(userAgent: Bot), "bot");

        await _e.SetSiteAsync(s => s with { BotsMayFetchLive = true });
        Assert.Equal(FeedLoadState.Loaded, (await Load(userAgent: Bot)).State);
    }

    [Fact]
    public async Task Cached_only_mode_causes_nothing()
    {
        await _e.SetSiteAsync(s => s with { CachedOnlyMode = true });

        Refused(await Load(), "cached_only");
    }

    [Fact]
    public async Task With_the_api_off_the_load_is_off()
    {
        await _e.SetSiteAsync(s => s with { MightPulseApiEnabled = false });

        Refused(await Load(), "off");
    }

    [Fact]
    public async Task A_feed_with_page_loading_switched_off_is_off() => Refused(await Load(rules: Rules with { Allowed = false }), "off");

    [Fact]
    public async Task A_visitor_without_the_feature_is_not_allowed()
    {
        await _e.Get<FeatureAccessStore>().SaveAsync("kingdom.feed-load", "signed-in");

        Refused(await Load(), "not_allowed");
    }

    [Fact]
    public async Task Without_a_request_nothing_is_allowed() =>
        Refused(await _e.Get<FeedPageLoader>().LoadAsync(Resource, Rules, Save, true, default), "not_allowed");

    [Fact]
    public async Task A_full_site_cap_refuses() => Refused(await Load(rules: Rules with { MaxPerDay = 0 }), "site_cap");

    [Fact]
    public async Task A_full_visitor_cap_refuses() => Refused(await Load(rules: Rules with { MaxPerVisitor = 0 }), "visitor_cap");

    [Fact]
    public async Task Without_a_usable_key_the_load_is_refused()
    {
        using var e = new FeedTestSite(withKey: false);

        var load = await LoadAsync(e);

        Assert.Equal((FeedLoadState.Refused, "no_key"), (load.State, load.Reason));
        Assert.Equal(0, e.Fake.TotalCalls);
    }

    [Fact]
    public async Task With_no_room_in_the_lane_the_load_is_busy_and_does_not_count_for_the_visitor()
    {
        await _e.SetSiteAsync(s => s with { VisitorLanePerVisitor = 1 });
        var held = FeedTestSite.Gate();
        Assert.NotNull(
            _e.Lane.TryStart(
                new KingdomResource(7),
                async (_, ct) =>
                {
                    await held.Task.WaitAsync(ct);
                    return new MightPulseResult<object>(MightPulseStatus.Ok);
                },
                owner: "ip:10.0.0.1"
            )
        );
        var one = Rules with { MaxPerVisitor = 1 };

        Refused(await Load(rules: one), "busy");

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        Assert.Equal(FeedLoadState.Loaded, (await Load(rules: one)).State);
    }

    [Fact]
    public async Task A_load_is_charged_to_the_feeds_source()
    {
        Assert.Equal(FeedLoadState.Loaded, (await Load()).State);

        Assert.Equal(1, await _e.Get<ApiCallLog>().CallsTodayAsync([Source]));
        Assert.Equal(MightPulseStatus.Ok, Assert.Single(_saved).Status);
    }

    [Fact]
    public async Task Not_found_is_saved_and_loaded_and_the_poller_reads_ready()
    {
        _e.Fake.KingdomTransfers.Returns(MightPulseStatus.NotFound);

        Assert.Equal(FeedLoadState.Loaded, (await Load()).State);

        Assert.Equal(MightPulseStatus.NotFound, Assert.Single(_saved).Status);
        Assert.Equal(FetchState.Ready, await _e.Get<ResilientMightPulseClient>().StateOfAsync(Resource.Key, default));
    }

    [Fact]
    public async Task A_failed_read_is_saved_and_failed()
    {
        _e.Fake.KingdomTransfers.Returns(MightPulseStatus.Unavailable);

        Assert.Equal(FeedLoadState.Failed, (await Load()).State);

        Assert.Equal(MightPulseStatus.Unavailable, Assert.Single(_saved).Status);
    }

    [Theory]
    [InlineData(MightPulseStatus.Ok)]
    [InlineData(MightPulseStatus.NotFound)]
    public async Task An_answer_save_calls_unusable_is_failed_and_not_handed_over(MightPulseStatus status)
    {
        _e.Fake.KingdomTransfers.Result = new(status, status == MightPulseStatus.Ok ? new KingdomTransfersDto { Ok = true } : null);

        var load = await Load(save: (_, _) => Task.FromResult(false));

        Assert.Equal(FeedLoadState.Failed, load.State);
        Assert.Equal(FetchState.Unavailable, await _e.Get<ResilientMightPulseClient>().StateOfAsync(Resource.Key, default));
    }

    [Fact]
    public async Task A_read_that_throws_is_a_failed_result_that_is_saved()
    {
        _e.Fake.KingdomTransfers.Throws = new InvalidOperationException("boom");

        Assert.Equal(FeedLoadState.Failed, (await Load()).State);

        Assert.Equal(MightPulseStatus.Unavailable, Assert.Single(_saved).Status);
    }

    [Fact]
    public async Task A_throwing_save_is_a_failure()
    {
        Task<bool> Broken(MightPulseResult<object> r, CancellationToken ct) => throw new InvalidOperationException("no database");

        Assert.Equal(FeedLoadState.Failed, (await Load(save: Broken)).State);

        // The entry left the map: the next view reads again.
        Assert.Equal(FeedLoadState.Loaded, (await Load()).State);
        Assert.Equal(2, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task Two_views_at_once_make_one_call_and_both_get_loaded()
    {
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var first = Load();
        Assert.True(await Eventually.UntilAsync(() => _e.Fake.KingdomTransfers.Calls > 0));
        var second = await JoinAsync();
        held.SetResult();

        Assert.Equal(FeedLoadState.Loaded, (await first).State);
        Assert.Equal(FeedLoadState.Loaded, (await second).State);
        Assert.Equal(1, _e.Fake.KingdomTransfers.Calls);
        Assert.Single(_saved);
    }

    [Fact]
    public async Task Joining_skips_the_caps_but_not_the_bot_rule()
    {
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;
        Assert.Equal(FeedLoadState.Loading, (await Load(wait: false)).State);
        var none = Rules with { MaxPerDay = 0, MaxPerVisitor = 0, Allowed = false };

        var bot = await Load(rules: none, userAgent: Bot, wait: false);
        var joined = await Load(rules: none, wait: false);

        Assert.Equal((FeedLoadState.Refused, "bot"), (bot.State, bot.Reason));
        Assert.Equal(FeedLoadState.Loading, joined.State);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        Assert.Equal(1, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task A_view_as_the_first_read_ends_does_not_pass_a_full_cap()
    {
        var one = Rules with { MaxPerDay = 1 };
        var saving = FeedTestSite.Gate();
        var held = FeedTestSite.Gate();
        async Task<bool> Slow(MightPulseResult<object> r, CancellationToken ct)
        {
            saving.TrySetResult();
            await held.Task;
            return true;
        }

        var first = Load(rules: one, save: Slow);
        await saving.Task;
        // The answer is in but not saved yet: this view joins.
        var second = await JoinAsync(one, Slow);
        held.SetResult();
        Assert.Equal(FeedLoadState.Loaded, (await first).State);
        Assert.Equal(FeedLoadState.Loaded, (await second).State);

        // The read is over: the next view is checked again, and the cap is full.
        var third = await Load(rules: one);

        Assert.Equal((FeedLoadState.Refused, "site_cap"), (third.State, third.Reason));
        Assert.Equal(1, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task The_site_cap_counts_the_ledger_and_the_running_reads()
    {
        var two = Rules with { MaxPerDay = 2 };
        var log = _e.Get<ApiCallLog>();
        log.Record(new ApiCall(_e.Clock.GetUtcNow().UtcDateTime, Source, "kingdomtransfers:9:2026-11", "Ok", null, 1, null, null));
        log.Record(new ApiCall(_e.Clock.GetUtcNow().UtcDateTime, ApiCallSource.Transfers, "transfers", "Ok", null, 1, null, null));
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;
        Assert.Equal(FeedLoadState.Loading, (await Load(rules: two, wait: false)).State);

        var next = await Load(Other, two);

        Assert.Equal((FeedLoadState.Refused, "site_cap"), (next.State, next.Reason));
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        Assert.Equal(1, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task Reads_that_hang_still_fill_the_site_cap()
    {
        // The page waits longer than the read may take, so each view returns only when its read is over.
        await _e.SetSiteAsync(s => s with { VisitorFetchSeconds = 5, LiveWaitSeconds = 30 });
        var two = Rules with { MaxPerDay = 2 };
        _e.Fake.KingdomTransfers.Gate = FeedTestSite.Gate().Task; // never answers
        foreach (var (resource, call) in new[] { (Resource, 1), (Other, 2) })
        {
            var view = Load(resource, two);
            Assert.True(await Eventually.UntilAsync(() => _e.Fake.KingdomTransfers.Calls == call));
            _e.Clock.Advance(TimeSpan.FromSeconds(5));
            Assert.Equal(FeedLoadState.Failed, (await view).State);
        }

        var third = await Load(new KingdomTransfersResource(1503, "2026-11"), two, wait: false);

        Assert.Equal((FeedLoadState.Refused, "site_cap"), (third.State, third.Reason));
        Assert.Equal(2, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task Only_a_read_the_visitor_started_counts_against_their_cap()
    {
        var one = Rules with { MaxPerVisitor = 1 };
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;
        Assert.Equal(FeedLoadState.Loading, (await Load(rules: one, wait: false)).State);

        // The second visitor joins, and is refused once: neither spends their one read.
        Assert.Equal(FeedLoadState.Loading, (await Load(rules: one, wait: false, ip: "10.0.0.2")).State);
        Assert.Equal("off", (await Load(Other, one with { Allowed = false }, ip: "10.0.0.2")).Reason);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));

        Assert.Equal(FeedLoadState.Loaded, (await Load(Other, one, ip: "10.0.0.2")).State);
        Assert.Equal("visitor_cap", (await Load(rules: one, ip: "10.0.0.2")).Reason);
        Assert.Equal("visitor_cap", (await Load(Other, one)).Reason);
    }

    [Fact]
    public async Task Each_feed_has_its_own_cap_per_visitor()
    {
        var one = Rules with { MaxPerVisitor = 1 };
        Assert.Equal(FeedLoadState.Loaded, (await Load(rules: one)).State);
        Assert.Equal("visitor_cap", (await Load(Other, one)).Reason);

        var otherFeed = await Load(Other, one with { Source = "appointments-page" });

        Assert.Equal(FeedLoadState.Loaded, otherFeed.State);
        Assert.Equal("visitor_cap", (await Load(rules: one with { Source = "appointments-page" })).Reason);
    }

    [Fact]
    public async Task The_visitor_cap_starts_again_at_midnight_utc()
    {
        var one = Rules with { MaxPerVisitor = 1 };
        _e.Clock.Advance(TimeSpan.FromHours(13)); // 23:00 UTC
        Assert.Equal(FeedLoadState.Loaded, (await Load(rules: one)).State);
        Assert.Equal("visitor_cap", (await Load(Other, one)).Reason);
        Assert.Equal(FeedLoadState.Loaded, (await Load(Other, one, ip: "10.0.0.2")).State);
        // The owner has no cap.
        Assert.Equal(FeedLoadState.Loaded, (await Load(rules: one, owner: true)).State);
        Assert.Equal(FeedLoadState.Loaded, (await Load(rules: one, owner: true)).State);

        _e.Clock.Advance(TimeSpan.FromHours(2));

        Assert.Equal(FeedLoadState.Loaded, (await Load(Other, one)).State);
    }

    [Fact]
    public async Task A_visitor_who_leaves_does_not_lose_the_read()
    {
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;
        using var leaving = new CancellationTokenSource();
        var page = Load(ct: leaving.Token);
        Assert.True(await Eventually.UntilAsync(() => _e.Fake.KingdomTransfers.Calls > 0));

        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => page);
        held.SetResult();

        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        Assert.Equal(MightPulseStatus.Ok, Assert.Single(_saved).Status);
    }

    [Fact]
    public async Task Past_the_wait_the_answer_is_loading_with_the_key()
    {
        await _e.SetSiteAsync(s => s with { LivePollSeconds = 4 });
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var load = await _e.InRequestAsync(
            (_, http) =>
            {
                PageWaitBudget.Remaining(http, 0, _e.Clock); // the page's wait is used up
                return _e.Get<FeedPageLoader>().LoadAsync(Resource, Rules, Save, true, default);
            }
        );

        Assert.Equal(FeedLoadState.Loading, load.State);
        Assert.Equal(Resource.Key, load.FetchingKey);
        Assert.Equal(4, load.RetryAfterSeconds);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
    }
}
