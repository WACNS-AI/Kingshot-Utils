using System.Net;
using System.Text.Json;
using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class CrawlerJobTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private static T Fixture<T>(string name) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)), MightPulseJson.Options)!;

    /// <summary>Answers like MightPulse from the recorded fixtures; any key can be overridden.</summary>
    private sealed class FakeRefresher : IMightPulseRefresher
    {
        public List<string> Calls { get; } = [];
        public Dictionary<string, MightPulseResult<object>> Overrides { get; } = new(StringComparer.Ordinal);
        public Func<string, MightPulseResult<object>?>? Rule { get; set; }
        public TimeSpan Delay { get; set; }
        private int _running;
        public int MaxRunning;

        private async Task<MightPulseResult<object>> SlowAsync(MightPulseResource r, CancellationToken ct)
        {
            var now = Interlocked.Increment(ref _running);
            lock (Calls)
                MaxRunning = Math.Max(MaxRunning, now);
            await Task.Delay(Delay, ct);
            Interlocked.Decrement(ref _running);
            return new MightPulseResult<object>(MightPulseStatus.Ok, r is AllianceResource ? Fixture<AllianceDto>("alliance_full.json") : null);
        }

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            Assert.Equal(CallPriority.Background, p);
            Assert.Null(userId);
            lock (Calls)
                Calls.Add(r.Key);
            if (Delay > TimeSpan.Zero)
                return SlowAsync(r, ct);
            if (Overrides.TryGetValue(r.Key, out var o))
                return Task.FromResult(o);
            if (Rule?.Invoke(r.Key) is { } ruled)
                return Task.FromResult(ruled);
            object? value = r switch
            {
                KingdomResource => Fixture<KingdomDetailDto>("kingdom_boards.json"),
                AllianceMembersResource => Fixture<AllianceMembersDto>("alliance_members_full.json"),
                AllianceResource => Fixture<AllianceDto>("alliance_full.json"),
                RanksResource => new RanksDto { Ok = true },
                PlayersBatchResource b => new PlayersBatchDto
                {
                    Ok = true,
                    Players = b
                        .Ids.Select(id => new PlayerDto
                        {
                            GovernorId = long.Parse(id),
                            Player = new PlayerBaseDto { GovernorId = long.Parse(id), NickName = "P" + id },
                        })
                        .ToList(),
                },
                _ => null,
            };
            return Task.FromResult(new MightPulseResult<object>(MightPulseStatus.Ok, value));
        }
    }

    private sealed class Env : IDisposable
    {
        public SiteFactory Site { get; }
        public Kingshot_Utils.Jobs.JobStatus? Status { get; }
        public FakeRefresher Refresher { get; } = new();
        public CrawlerJob Job { get; }
        public FaultyMySqlDb? Faulty { get; }
        public MightPulseCache Cache { get; } = new(new FixedTimeProvider());
        public IMySqlDb Db => Site.Services.GetRequiredService<IMySqlDb>();
        public ISettings Catalog => Site.Services.GetRequiredService<ISettings>();
        public ISiteSettingsService Settings => Site.Services.GetRequiredService<ISiteSettingsService>();
        public StoredResourceStore Store => Site.Services.GetRequiredService<StoredResourceStore>();

        /// <param name="track">Reports to a job-status recorder, on a site whose own jobs are off so nothing else writes the row.</param>
        /// <param name="failWhen">Makes the crawler's queries that match throw.</param>
        public Env(
            Kingshot_Utils.MightPulse.Keys.ApiKeyPool? pool = null,
            TimeProvider? clock = null,
            bool track = false,
            Func<string, bool>? failWhen = null,
            Exception? fault = null
        )
        {
            Site = track ? new SiteFactory().WithConfig("Jobs:Enabled", "false") : new SiteFactory();
            Status = track ? new Kingshot_Utils.Jobs.JobStatus(Db, new FixedTimeProvider()) : null;
            Faulty = failWhen is null ? null : new FaultyMySqlDb(Db, failWhen);
            if (Faulty is not null && fault is not null)
                Faulty.Fault = fault;
            var jobDb = Faulty ?? Db;
            Job = new CrawlerJob(Refresher, Store, Settings, jobDb, clock ?? new FixedTimeProvider(), new SummaryCache(TimeProvider.System), pool: pool, mightPulseCache: Cache, jobStatus: Status, catalog: Catalog);
        }

        public async Task Configure(Func<SiteSettings, SiteSettings> change) => await Settings.SaveAsync(change(await Settings.GetAsync()));

        public Task<DateTime?> DueOf(string key) =>
            Db.QuerySingleOrDefaultAsync<DateTime?>("SELECT due_utc FROM crawl_queue WHERE resource_key = @key", new { key });

        public void Dispose() => Site.Dispose();
    }

    private static SiteSettings Home(SiteSettings s) =>
        s with
        {
            HomeKingdomId = 1241,
            CrawlerEnabled = true,
            CrawlerScope = CrawlerScope.Home,
            CrawlerAlliancesPerKingdom = 3,
            CrawlerMaxCallsPerMinute = 1000,
            CrawlerTickSeconds = 60,
            CrawlerParallelism = 1, // the order checks below need one call at a time
            CrawlerMaxCallsPerDay = 10_000,
            CrawlerIntervalHours = 24,
            CrawlerTopPlayers = true,
            CrawlerPlayerDetails = false,
            CrawlerRefreshStored = false,
        };

    [Fact]
    public async Task Reports_idle_with_its_success_next_run_and_backlog_after_a_normal_tick()
    {
        using var e = new Env(track: true);
        await e.Configure(Home);

        await e.Job.RunOnceAsync(T0, default);

        var row = Assert.Single(await e.Status!.AllAsync());
        Assert.Equal("crawler", row.Job);
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Idle, row.State);
        Assert.Equal(T0, row.LastSuccessUtc);
        Assert.Equal(T0.AddSeconds(60), row.NextRunUtc);
        Assert.NotNull(row.Backlog);
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task Reports_failed_and_rethrows_when_a_tick_breaks_then_recovers_on_the_next_one()
    {
        using var e = new Env(track: true, failWhen: sql => sql.Contains("queue_class = 1, last_outcome = 'expired'", StringComparison.Ordinal));
        await e.Configure(Home);

        await Assert.ThrowsAsync<InvalidOperationException>(() => e.Job.RunOnceAsync(T0, default));

        var failed = Assert.Single(await e.Status!.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Failed, failed.State);
        Assert.Equal("the database went away", failed.LastError);
        Assert.Null(failed.LastSuccessUtc);
        Assert.Equal(T0.AddSeconds(60), failed.NextRunUtc); // the retry time is shown, not "unknown"

        e.Faulty!.Broken = false;
        await e.Job.RunOnceAsync(T0.AddSeconds(60), default);

        var recovered = Assert.Single(await e.Status!.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Idle, recovered.State);
        Assert.NotNull(recovered.LastSuccessUtc);
        Assert.Null(recovered.LastError);
    }

    [Fact]
    public async Task A_timeout_that_surfaces_as_a_cancellation_while_the_site_is_running_is_reported_failed_and_rethrown()
    {
        using var e = new Env(
            track: true,
            failWhen: sql => sql.Contains("queue_class = 1, last_outcome = 'expired'", StringComparison.Ordinal),
            fault: new TaskCanceledException("the request timed out")
        );
        await e.Configure(Home);

        await Assert.ThrowsAsync<TaskCanceledException>(() => e.Job.RunOnceAsync(T0, CancellationToken.None));

        var failed = Assert.Single(await e.Status!.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Failed, failed.State);
        Assert.Equal("the request timed out", failed.LastError);
    }

    [Theory]
    [InlineData(MightPulseStatus.InvalidRequest, "list_rejected")]
    [InlineData(MightPulseStatus.Unavailable, "list_failed")]
    public async Task Reports_failed_with_an_actionable_error_when_the_kingdom_list_cannot_be_read(MightPulseStatus answer, string problem)
    {
        using var e = new Env(track: true);
        await e.Configure(s => Home(s) with { CrawlerScope = CrawlerScope.All, CrawlerKingdomPageSize = 100 }); // saved before the API said 96 is the most
        e.Refresher.Rule = key => key == "kingdoms:1:96" ? new(answer, null) : null;

        await e.Job.RunOnceAsync(T0, default);

        var row = Assert.Single(await e.Status!.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Failed, row.State);
        Assert.Contains(problem, row.LastError);
        Assert.Contains("Check the", row.LastError);
        Assert.Null(row.LastSuccessUtc); // the tick did not succeed
        Assert.Equal(T0.AddSeconds(60), row.NextRunUtc);
    }

    [Fact]
    public async Task Reports_off_while_the_switch_is_off()
    {
        using var e = new Env(track: true);
        await e.Configure(s => Home(s) with { CrawlerEnabled = false });

        await e.Job.RunOnceAsync(T0, default);

        Assert.Equal(Kingshot_Utils.Jobs.JobState.Off, Assert.Single(await e.Status!.AllAsync()).State);
    }

    [Fact]
    public async Task Does_nothing_while_disabled()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerEnabled = false });
        Assert.Equal(0, await e.Job.RunOnceAsync(T0, default));
        Assert.Empty(e.Refresher.Calls);
    }

    [Fact]
    public async Task Walks_the_home_kingdom_to_its_top_alliances_then_waits_for_the_interval()
    {
        using var e = new Env();
        await e.Configure(Home);

        Assert.Equal(4, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal("kingdom:1241", e.Refresher.Calls[0]);
        Assert.Equal(3, e.Refresher.Calls.Count(c => c.StartsWith("alliance:1241:", StringComparison.Ordinal)));
        Assert.DoesNotContain("ranks:1241:personal_power", e.Refresher.Calls); // the kingdom answer already carried the board
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("kingdom:1241"));

        e.Refresher.Calls.Clear();
        Assert.Equal(0, await e.Job.RunOnceAsync(T0.AddHours(1), default));
        Assert.Equal(4, await e.Job.RunOnceAsync(T0.AddHours(24), default));
    }

    [Fact]
    public async Task Daily_and_per_tick_budgets_hold_and_are_counted()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerMaxCallsPerDay = 2 });

        Assert.Equal(2, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(0, await e.Job.RunOnceAsync(T0.AddMinutes(1), default));
        Assert.Equal("budget", e.Job.LastStop);
        Assert.Equal(2, await e.Db.ExecuteScalarAsync<int>("SELECT calls FROM crawl_calls"));

        // A new UTC day has a new budget; a 1-per-minute limit with a 60 s tick allows one call per tick.
        await e.Configure(s => s with { CrawlerMaxCallsPerDay = 100, CrawlerMaxCallsPerMinute = 1 });
        Assert.Equal(1, await e.Job.RunOnceAsync(T0.AddDays(1), default));
    }

    [Fact]
    public async Task Stops_without_spending_when_no_key_is_available_and_backs_off_failures()
    {
        using var e = new Env();
        await e.Configure(Home);

        e.Refresher.Rule = _ => new MightPulseResult<object>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key");
        Assert.Equal(0, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal("no_key", e.Job.LastStop);
        Assert.Equal(T0.UtcDateTime, await e.DueOf("kingdom:1241")); // still due

        e.Refresher.Rule = _ => new MightPulseResult<object>(MightPulseStatus.Unavailable, ErrorCode: "timeout");
        await e.Configure(s => s with { CrawlerRetryMinutes = 10 });
        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(T0.AddMinutes(10).UtcDateTime, await e.DueOf("kingdom:1241"));
        Assert.Equal(1, await e.Job.RunOnceAsync(T0.AddMinutes(10), default));
        Assert.Equal(T0.AddMinutes(30).UtcDateTime, await e.DueOf("kingdom:1241")); // doubled
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task Follow_up_runs_after_the_daily_cap_and_records_only_an_unexpected_charge(bool free, int charge)
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerAlliancesPerKingdom = 1 });
        var alliance = Fixture<AllianceDto>("alliance_full.json");
        var allianceCalls = 0;
        e.Refresher.Rule = key =>
            !key.StartsWith("alliance:", StringComparison.Ordinal) ? null
            : ++allianceCalls == 1
                ? new MightPulseResult<object>(MightPulseStatus.Ok, alliance, RetryAfter: TimeSpan.FromSeconds(20), UpdateQueued: true)
            : new MightPulseResult<object>(MightPulseStatus.Ok, alliance, FreeCall: free);

        await e.Configure(s => s with { CrawlerMaxCallsPerDay = 2 });
        Assert.Equal(2, await e.Job.RunOnceAsync(T0, default)); // kingdom + alliance exhaust the daily crawler cap
        var key = e.Refresher.Calls.Single(c => c.StartsWith("alliance:", StringComparison.Ordinal));
        Assert.Equal(T0.AddSeconds(20).UtcDateTime, await e.DueOf(key));

        Assert.Equal(charge, await e.Job.RunOnceAsync(T0.AddSeconds(20), default));
        Assert.Equal(2, allianceCalls);
        Assert.Equal(T0.AddSeconds(20).AddHours(24).UtcDateTime, await e.DueOf(key));
        Assert.Equal(2 + charge, await e.Db.ExecuteScalarAsync<int>("SELECT calls FROM crawl_calls"));
    }

    private sealed class ObservingClock : TimeProvider
    {
        public FakeTimeProvider Clock { get; } = new(T0);
        public TaskCompletionSource FollowUpArmed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow() => Clock.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = Clock.CreateTimer(callback, state, dueTime, period);
            if (dueTime == TimeSpan.FromSeconds(20))
                FollowUpArmed.TrySetResult();
            return timer;
        }
    }

    [Fact]
    public async Task Worker_wakes_for_a_free_follow_up_before_an_hourly_tick()
    {
        var clock = new ObservingClock();
        using var e = new Env(clock: clock);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await e.Configure(s => Home(s) with { CrawlerAlliancesPerKingdom = 1, CrawlerTickSeconds = 3600 });
        var alliance = Fixture<AllianceDto>("alliance_full.json");
        var fetched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        e.Refresher.Rule = key =>
        {
            if (!key.StartsWith("alliance:", StringComparison.Ordinal))
                return null;
            if (++calls == 1)
                return new MightPulseResult<object>(MightPulseStatus.Ok, alliance, RetryAfter: TimeSpan.FromSeconds(20), UpdateQueued: true);
            fetched.TrySetResult();
            return new MightPulseResult<object>(MightPulseStatus.Ok, alliance, FreeCall: true);
        };

        await e.Job.StartAsync(deadline.Token);
        try
        {
            e.Job.RunNow();
            await clock.FollowUpArmed.Task.WaitAsync(deadline.Token);
            clock.Clock.Advance(TimeSpan.FromSeconds(20));
            await fetched.Task.WaitAsync(deadline.Token);
            Assert.Equal(2, calls);
        }
        finally
        {
            await e.Job.StopAsync(CancellationToken.None);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => T0;
    }

    [Theory]
    [InlineData(20)]
    [InlineData(3600)]
    public async Task Only_one_follow_up_and_none_when_turned_off(int retrySeconds)
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerAlliancesPerKingdom = 1 });
        var alliance = Fixture<AllianceDto>("alliance_full.json");
        e.Refresher.Rule = key =>
            key.StartsWith("alliance:", StringComparison.Ordinal)
                ? new MightPulseResult<object>(MightPulseStatus.Ok, alliance, RetryAfter: TimeSpan.FromSeconds(retrySeconds), UpdateQueued: true)
                : null;

        await e.Job.RunOnceAsync(T0, default);
        var key = e.Refresher.Calls.Single(c => c.StartsWith("alliance:", StringComparison.Ordinal));
        var delay = TimeSpan.FromSeconds(retrySeconds);
        var at = T0 + delay;
        if (delay > CrawlerJob.MaxFollowUpDelay)
        {
            Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf(key));
            return;
        }
        Assert.Equal(at.UtcDateTime, await e.DueOf(key));
        await e.Job.RunOnceAsync(at, default);
        Assert.Equal(at.AddHours(24).UtcDateTime, await e.DueOf(key)); // still updating: back to the normal schedule

        await e.Configure(s => s with { CrawlerFollowUp = false });
        var later = at.AddHours(24);
        await e.Job.RunOnceAsync(later, default);
        Assert.Equal(later.AddHours(24).UtcDateTime, await e.DueOf(key));
    }

    [Fact]
    public async Task With_members_full_billed_as_one_request_an_alliance_and_all_its_members_cost_one_call()
    {
        using var e = new Env();
        Assert.True((await e.Catalog.SetAsync("quota.cost.alliancefull", "\"PerCall\"", null)).Ok);
        await e.Configure(s =>
            Home(s) with
            {
                CrawlerAlliancesPerKingdom = 1,
                CrawlerTopPlayers = false,
                CrawlerPlayerDetails = true,
                CrawlerUnaffiliatedPlayers = false,
            }
        );
        var allianceKey = new AllianceResource(1241, "NAM").Key;
        e.Cache.Set(allianceKey, new MightPulseResult<AllianceDto>(MightPulseStatus.Ok, Fixture<AllianceDto>("alliance_full.json")));
        await e.Job.EnqueueAsync(["player:governor:134423818"], T0.AddMinutes(5)); // already queued on its own, due soon

        Assert.Equal(1 + 1, await e.Job.RunOnceAsync(T0, default)); // kingdom + the whole alliance
        Assert.Contains("alliancefull:1241:NAM", e.Refresher.Calls);
        Assert.DoesNotContain(e.Refresher.Calls, c => c.StartsWith("players:", StringComparison.Ordinal));
        Assert.DoesNotContain(e.Refresher.Calls, c => c.StartsWith("alliance:", StringComparison.Ordinal));

        Assert.Null(e.Cache.Get<AllianceDto>(allianceKey));

        // The alliance page reads the roster shape; each player page reads its own full copy.
        var roster = JsonSerializer.Deserialize<AllianceDto>((await e.Store.GetAsync(allianceKey))!.Json, MightPulseJson.Options)!;
        Assert.Equal(3, roster.Members!.Count);
        Assert.Equal("KungfuQwerty", roster.Members[0].NickName);
        Assert.Equal("R4", roster.Members[0].AllianceRankLabel);
        Assert.NotNull(roster.Members[0].Power);
        var player = JsonSerializer.Deserialize<PlayerDto>(
            (await e.Store.GetAsync("player:governor:134423818"))!.Json,
            MightPulseJson.Options
        )!;
        Assert.Equal("KungfuQwerty", player.NickName);
        Assert.NotEmpty(player.Heroes!);
        Assert.Equal(0, await e.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stored_resources WHERE kind = 'alliancefull'"));

        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf(allianceKey));
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("player:governor:134423818")); // done with the alliance
        Assert.Null(await e.DueOf("player:governor:1")); // members are not queued one by one
    }

    [Fact]
    public async Task Scaling_with_the_keys_spends_what_the_keys_allow_and_stops_without_keys()
    {
        var keys = new FakeApiKeyStore().Add(1).Add(2);
        using var e = new Env(new Kingshot_Utils.MightPulse.Keys.ApiKeyPool(keys, TimeProvider.System));
        // Fixed limits that would allow only one call: scaling ignores them.
        await e.Configure(s =>
            Home(s) with
            {
                CrawlerAutoScale = true,
                CrawlerKeySharePercent = 50,
                CrawlerMaxCallsPerMinute = 1,
                CrawlerMaxCallsPerDay = 1,
                CrawlerTickSeconds = 60,
                InteractiveDailyReserve = 0,
            }
        );

        Assert.Equal(4, await e.Job.RunOnceAsync(T0, default)); // kingdom + 3 alliances, well within 2 × 30 a minute
        Assert.Equal(new CrawlerCapacity(2, 30, 5_000, 12, 7), e.Job.LastCapacity);

        using var none = new Env(new Kingshot_Utils.MightPulse.Keys.ApiKeyPool(new FakeApiKeyStore(), TimeProvider.System));
        await none.Configure(s => Home(s) with { CrawlerAutoScale = true });
        Assert.Equal(0, await none.Job.RunOnceAsync(T0, default));
        Assert.Equal("no_key", none.Job.LastStop);
        Assert.Empty(none.Refresher.Calls);
    }

    [Fact]
    public async Task Players_in_no_alliance_are_fetched_from_the_kingdom_boards()
    {
        using var e = new Env();
        await e.Configure(s =>
            Home(s) with
            {
                CrawlerAlliancesPerKingdom = 0,
                CrawlerTopPlayers = false,
                CrawlerPlayerDetails = true,
                CrawlerUnaffiliatedPlayers = true,
            }
        );

        Assert.Equal(1 + 23, await e.Job.RunOnceAsync(T0, default)); // kingdom + the 23 players in no alliance: one call, billed per ID
        var batch = Assert.Single(e.Refresher.Calls, c => c.StartsWith("players:", StringComparison.Ordinal));
        Assert.Equal(23, batch["players:".Length..].Split(',').Length);

        using var off = new Env();
        await off.Configure(s =>
            Home(s) with
            {
                CrawlerAlliancesPerKingdom = 0,
                CrawlerTopPlayers = false,
                CrawlerPlayerDetails = true,
                CrawlerUnaffiliatedPlayers = false,
            }
        );
        Assert.Equal(1, await off.Job.RunOnceAsync(T0, default));
    }

    [Fact]
    public async Task Player_details_come_50_per_call_are_billed_per_player_and_stored_per_player()
    {
        using var e = new Env();
        await e.Configure(s =>
            Home(s) with
            {
                CrawlerAlliancesPerKingdom = 1,
                CrawlerTopPlayers = false,
                CrawlerPlayerDetails = true,
                CrawlerUnaffiliatedPlayers = false, // members with the alliance is on: billed per member it is not used
            }
        );

        var calls = await e.Job.RunOnceAsync(T0, default);
        var batches = e.Refresher.Calls.Where(c => c.StartsWith("players:", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, batches.Count); // 97 members: 50 + 47
        Assert.DoesNotContain(e.Refresher.Calls, c => c.StartsWith("alliancefull:", StringComparison.Ordinal));
        Assert.Equal(1 + 1 + 97, calls);
        Assert.Equal(99, await e.Db.ExecuteScalarAsync<int>("SELECT calls FROM crawl_calls"));
        Assert.NotNull(await e.Store.GetAsync("player:governor:134423818"));
        Assert.Equal(0, await e.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stored_resources WHERE kind = 'players'"));
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("player:governor:134423818"));
    }

    [Fact]
    public async Task Refreshes_every_stored_copy_older_than_the_interval()
    {
        using var e = new Env();
        await e.Configure(s =>
            Home(s) with
            {
                HomeKingdomId = null,
                CrawlerScope = CrawlerScope.List,
                CrawlerKingdoms = [],
                CrawlerRefreshStored = true,
            }
        );
        await e.Store.SaveAsync(new StoredCopy("events:77", "{}", MightPulseStatus.Ok, T0.AddHours(-30), 0, null, null));
        await e.Store.SaveAsync(new StoredCopy("events:78", "{}", MightPulseStatus.Ok, T0.AddHours(-2), 0, null, null));

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal(["events:77"], e.Refresher.Calls);
    }

    [Fact]
    public async Task All_scope_reads_the_kingdom_list_page_by_page()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerScope = CrawlerScope.All, CrawlerAlliancesPerKingdom = 0, CrawlerTopPlayers = false });
        e.Refresher.Rule = key =>
            key switch
            {
                "kingdoms:1:24" => new(
                    MightPulseStatus.Ok,
                    new KingdomPage
                    {
                        Ok = true,
                        Page = 1,
                        Pages = 2,
                        Kingdoms = [new KingdomDto { Kid = 5 }, new KingdomDto { Kid = 6 }],
                    }
                ),
                "kingdoms:2:24" => new(
                    MightPulseStatus.Ok,
                    new KingdomPage
                    {
                        Ok = true,
                        Page = 2,
                        Pages = 2,
                        Kingdoms = [new KingdomDto { Kid = 7 }],
                    }
                ),
                _ => null,
            };

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal(["kingdoms:1:24", "kingdom:5", "kingdom:6"], e.Refresher.Calls);
        e.Refresher.Calls.Clear();
        await e.Job.RunOnceAsync(T0.AddMinutes(1), default);
        Assert.Equal(["kingdoms:2:24", "kingdom:7"], e.Refresher.Calls);
        Assert.NotNull((await e.Job.StatsAsync()).AllKingdomsListedUtc);

        e.Refresher.Calls.Clear();
        await e.Job.RunOnceAsync(T0.AddMinutes(2), default);
        Assert.Empty(e.Refresher.Calls); // listed, and everything is fresh
    }

    [Fact]
    public async Task All_scope_restarts_the_list_after_a_page_size_change()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerScope = CrawlerScope.All, CrawlerKingdomPageSize = 24 });
        e.Refresher.Rule = key => key == "kingdoms:1:24"
            ? new(MightPulseStatus.Ok, new KingdomPage { Ok = true, Page = 1, Pages = 2, Kingdoms = [new KingdomDto { Kid = 5 }] })
            : null;
        await e.Job.RunOnceAsync(T0, default);

        e.Refresher.Calls.Clear();
        await e.Configure(s => s with { CrawlerKingdomPageSize = 48 });
        await e.Job.RunOnceAsync(T0.AddMinutes(1), default);

        Assert.Contains("kingdoms:1:48", e.Refresher.Calls);
        Assert.DoesNotContain("kingdoms:2:48", e.Refresher.Calls);
    }

    [Fact]
    public async Task All_scope_uses_the_page_size_setting_and_reports_a_refused_list()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with { CrawlerScope = CrawlerScope.All, CrawlerKingdomPageSize = 100 }); // saved before the API said 96 is the most
        e.Refresher.Rule = key => key == "kingdoms:1:96" ? new(MightPulseStatus.InvalidRequest, null) : null;

        await e.Job.RunOnceAsync(T0, default);

        Assert.Equal(["kingdoms:1:96"], e.Refresher.Calls);
        Assert.Equal("list_rejected", (await e.Job.StatsAsync()).LastStop);
        Assert.Equal(1, (await e.Job.StatsAsync()).AllKingdomsNextPage ?? 1);
    }

    [Fact]
    public async Task Calls_run_in_parallel_up_to_the_setting_and_never_past_the_budget()
    {
        using var e = new Env();
        await e.Configure(s =>
            Home(s) with
            {
                CrawlerParallelism = 4,
                CrawlerMaxCallsPerMinute = 10,
                CrawlerTickSeconds = 60,
                CrawlerTopPlayers = false,
            }
        );
        await e.Job.EnqueueAsync([.. Enumerable.Range(1, 30).Select(i => $"alliance:1241:A{i:00}")], T0);
        e.Refresher.Delay = TimeSpan.FromMilliseconds(150);

        var spent = await e.Job.RunOnceAsync(T0, default);

        Assert.Equal(10, spent); // the per-tick budget (10 a minute, 60-second tick)
        Assert.Equal(10, e.Refresher.Calls.Count);
        Assert.Equal(4, e.Refresher.MaxRunning);
    }

    [Fact]
    public async Task Never_attempted_work_precedes_a_recently_attempted_due_revisit()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 1,
            CrawlerPriorityAfterOverdueHours = 24,
            CrawlerPriorityAfterFetchHours = 336,
        });
        await e.Job.EnqueueAsync(["alliance:1241:NEW", "alliance:1241:OLD"], T0.AddHours(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 1, last_attempt_utc = @fetched, last_fetched_utc = @fetched WHERE resource_key = @key",
            new { fetched = T0.AddHours(-2).UtcDateTime, key = "alliance:1241:OLD" }
        );

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["alliance:1241:NEW"], e.Refresher.Calls);
        Assert.Equal(1, await e.Job.RunOnceAsync(T0.AddMinutes(1), default));
        Assert.Equal(["alliance:1241:NEW", "alliance:1241:OLD"], e.Refresher.Calls);
    }

    [Fact]
    public async Task Never_attempted_kingdom_precedes_older_alliance_backlog()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 1,
        });
        await e.Job.EnqueueAsync(["alliance:1241:OLD"], T0.AddHours(-2));
        await e.Job.EnqueueAsync(["kingdom:1241"], T0.AddHours(-1));

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["kingdom:1241"], e.Refresher.Calls);
    }

    [Theory]
    [InlineData(-25, -2)] // overdue threshold
    [InlineData(-1, -337)] // time since the last successful fetch
    public async Task Urgent_due_revisit_precedes_never_attempted_work(int dueHours, int fetchedHours)
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 1,
            CrawlerPriorityAfterOverdueHours = 24,
            CrawlerPriorityAfterFetchHours = 336,
        });
        await e.Job.EnqueueAsync(["alliance:1241:NEW"], T0.AddHours(-1));
        await e.Job.EnqueueAsync(["alliance:1241:OLD"], T0.AddHours(dueHours));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 1, last_attempt_utc = @attempt, last_fetched_utc = @fetched WHERE resource_key = @key",
            new { attempt = T0.AddHours(-2).UtcDateTime, fetched = T0.AddHours(fetchedHours).UtcDateTime, key = "alliance:1241:OLD" }
        );

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["alliance:1241:OLD"], e.Refresher.Calls);
    }

    [Fact]
    public async Task Revisits_matching_both_thresholds_are_selected_only_once()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 2,
            CrawlerPriorityAfterOverdueHours = 24,
            CrawlerPriorityAfterFetchHours = 336,
        });
        await e.Job.EnqueueAsync(["alliance:1241:OLD"], T0.AddHours(-25));
        await e.Job.EnqueueAsync(["alliance:1241:NEW"], T0.AddHours(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 1, last_attempt_utc = @fetched, last_fetched_utc = @fetched WHERE resource_key = @key",
            new { fetched = T0.AddHours(-337).UtcDateTime, key = "alliance:1241:OLD" }
        );

        Assert.Equal(2, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["alliance:1241:OLD", "alliance:1241:NEW"], e.Refresher.Calls);
    }

    [Fact]
    public async Task Player_follow_up_reuses_the_original_batch_ahead_of_new_queue_rows()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 2,
        });
        const string batchKey = "players:10001,10002";
        var calls = 0;
        e.Refresher.Rule = key => key != batchKey ? null :
            new MightPulseResult<object>(MightPulseStatus.Ok, new PlayersBatchDto
            {
                Players =
                [
                    new PlayerDto { GovernorId = 10001, Fresh = calls > 0, RetryAfter = 20 },
                    new PlayerDto { GovernorId = 10002, Fresh = true },
                ],
            }, FreeCall: ++calls > 1);

        await e.Job.EnqueueAsync(["player:governor:10001", "player:governor:10002"], T0);
        Assert.Equal(2, await e.Job.RunOnceAsync(T0, default));
        await e.Job.EnqueueAsync(["player:governor:10003"], T0.AddSeconds(1));

        Assert.Equal(1, await e.Job.RunOnceAsync(T0.AddSeconds(20), default));
        Assert.Equal([batchKey, batchKey, "players:10003"], e.Refresher.Calls);
    }

    private static SiteSettings PlayersOnly(SiteSettings s) =>
        Home(s) with { CrawlerScope = CrawlerScope.List, CrawlerKingdoms = [] };

    private static List<string> PlayerKeys(int count) => [.. Enumerable.Range(10_001, count).Select(i => $"player:governor:{i}")];

    [Fact]
    public async Task A_list_of_players_is_cut_to_the_budget_left_unless_it_is_billed_as_one_request()
    {
        using var e = new Env();
        await e.Configure(s => PlayersOnly(s) with { CrawlerMaxCallsPerMinute = 30 });
        await e.Job.EnqueueAsync(PlayerKeys(60), T0);

        Assert.Equal(30, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(30, Assert.Single(e.Refresher.Calls)["players:".Length..].Split(',').Length);

        Assert.True((await e.Catalog.SetAsync("quota.cost.players", "\"PerCall\"", null)).Ok);
        await e.Job.EnqueueAsync([.. PlayerKeys(160).Skip(60)], T0);
        e.Refresher.Calls.Clear();
        Assert.Equal(3, await e.Job.RunOnceAsync(T0.AddMinutes(1), default)); // 130 players, 50 to a call
    }

    [Fact]
    public async Task Players_the_answer_leaves_out_are_scheduled_by_the_reason_it_gives()
    {
        using var e = new Env();
        await e.Configure(s => PlayersOnly(s) with { CrawlerRetryMinutes = 10, CrawlerFollowUp = false });
        e.Refresher.Rule = _ => new MightPulseResult<object>(
            MightPulseStatus.Ok,
            JsonSerializer.Deserialize<PlayersBatchDto>(
                """{"ok":true,"players":[{"governor_id":10001}],"not_found":[10002],"pending":[10003],"failed":["10004"],"refresh":{},"retry_after":20}""",
                MightPulseJson.Options
            )
        );
        await e.Job.EnqueueAsync(PlayerKeys(4), T0);

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("player:governor:10001"));
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("player:governor:10002")); // no such player: not every few minutes for ever
        Assert.Equal(T0.AddMinutes(10).UtcDateTime, await e.DueOf("player:governor:10003"));
        Assert.Equal(T0.AddMinutes(10).UtcDateTime, await e.DueOf("player:governor:10004"));

        await e.Job.RunOnceAsync(T0.AddMinutes(10), default);
        await e.Job.RunOnceAsync(T0.AddMinutes(20), default);
        Assert.Equal(T0.AddMinutes(20 + 20).UtcDateTime, await e.DueOf("player:governor:10003")); // still pending: waits longer each time
        Assert.Equal(T0.AddMinutes(10 + 20).UtcDateTime, await e.DueOf("player:governor:10004"));
    }

    [Fact]
    public async Task Only_players_with_an_update_on_its_way_are_followed_up()
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        e.Refresher.Rule = _ => new MightPulseResult<object>(MightPulseStatus.Ok, new PlayersBatchDto
        {
            Players =
            [
                new PlayerDto { GovernorId = 10001, Fresh = false, Refresh = "queued", RetryAfter = 20 },
                new PlayerDto { GovernorId = 10002, Fresh = false, Refresh = "cooldown" },
            ],
        }, UpdateQueued: true);
        await e.Job.EnqueueAsync(PlayerKeys(2), T0);

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal(T0.AddSeconds(20).UtcDateTime, await e.DueOf("player:governor:10001"));
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("player:governor:10002")); // asking again brings nothing and is charged
    }

    [Fact]
    public async Task An_alliance_with_all_its_members_is_never_followed_up()
    {
        using var e = new Env();
        Assert.True((await e.Catalog.SetAsync("quota.cost.alliancefull", "\"PerCall\"", null)).Ok);
        await e.Configure(s => PlayersOnly(s) with { CrawlerPlayerDetails = true });
        e.Refresher.Rule = _ => new MightPulseResult<object>(
            MightPulseStatus.Ok,
            Fixture<AllianceMembersDto>("alliance_members_full.json"),
            RetryAfter: TimeSpan.FromSeconds(20),
            UpdateQueued: true
        );
        await e.Job.EnqueueAsync(["alliance:1241:NAM"], T0);

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal(["alliancefull:1241:NAM"], e.Refresher.Calls);
        Assert.Equal(T0.AddHours(24).UtcDateTime, await e.DueOf("alliance:1241:NAM")); // that call is always charged in full
    }

    [Theory]
    [InlineData("kingdom:1241", "kingdom:1241")] // only players and alliances are updated on request
    [InlineData("alliance:1241:FUP", "alliancefull:1241:FUP")] // booked before that call was known to be charged in full
    public async Task A_booked_follow_up_that_would_be_charged_joins_the_paid_work(string row, string followUp)
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        await e.Job.EnqueueAsync([row], T0.AddMinutes(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 2, last_outcome = 'queued', followup_resource = @followUp, followup_until_utc = @expires WHERE resource_key = @row",
            new { followUp, expires = T0.AddMinutes(8).UtcDateTime, row }
        );

        Assert.True(await e.Job.RunOnceAsync(T0, default) > 0);
        Assert.Equal(row, e.Refresher.Calls[0]); // paid for from the budget, as itself
        Assert.Equal(0, await e.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crawl_queue WHERE queue_class = 2"));
    }

    [Fact]
    public async Task An_old_follow_up_paid_for_as_itself_gets_a_free_second_look_of_its_own()
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        await e.Job.EnqueueAsync(["alliance:1241:FUP"], T0.AddMinutes(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 2, last_outcome = 'queued', followup_resource = 'alliancefull:1241:FUP', followup_until_utc = @expires",
            new { expires = T0.AddMinutes(8).UtcDateTime }
        );
        e.Refresher.Rule = _ => new(MightPulseStatus.Ok, new AllianceDto(), RetryAfter: TimeSpan.FromSeconds(20), UpdateQueued: true);

        await e.Job.RunOnceAsync(T0, default);
        Assert.Equal("alliance:1241:FUP", await e.Db.ExecuteScalarAsync<string>("SELECT followup_resource FROM crawl_queue WHERE queue_class = 2"));
    }

    /// <summary>Refuses a list of players longer than <paramref name="room"/> says, as the key pool does, and takes what goes out off it.</summary>
    private static Func<string, MightPulseResult<object>?> WithRoomFor(int room) =>
        key =>
        {
            var requests = key.StartsWith("players:", StringComparison.Ordinal) ? key["players:".Length..].Split(',').Length : 1;
            if (requests > room)
                return new MightPulseResult<object>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room");
            room -= requests;
            return null;
        };

    [Fact]
    public async Task A_list_of_players_that_does_not_fit_this_minute_goes_out_in_parts()
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        e.Refresher.Rule = WithRoomFor(7);
        await e.Job.EnqueueAsync(PlayerKeys(12), T0);

        Assert.Equal(7, await e.Job.RunOnceAsync(T0, default)); // 6 and 1; nothing refused is counted
        Assert.Equal("no_room", e.Job.LastStop); // not even one more fits
        Assert.Equal(5, await e.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crawl_queue WHERE due_utc <= @now", new { now = T0.UtcDateTime }));

        e.Refresher.Rule = null;
        Assert.Equal(5, await e.Job.RunOnceAsync(T0.AddMinutes(1), default));
        Assert.Null(e.Job.LastStop);
    }

    [Fact]
    public async Task A_free_second_look_that_does_not_fit_this_minute_waits_and_the_tick_goes_on()
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        const string batchKey = "players:10001,10002";
        await e.Job.EnqueueAsync([.. PlayerKeys(2), "alliance:1241:NEW"], T0.AddMinutes(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 2, last_outcome = 'queued', followup_resource = @batchKey, followup_until_utc = @expires WHERE kind = 'player'",
            new { batchKey, expires = T0.AddMinutes(8).UtcDateTime }
        );
        e.Refresher.Rule = key => key == batchKey ? new(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room") : null;

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal([batchKey, "alliance:1241:NEW"], e.Refresher.Calls);
        Assert.Equal(T0.AddSeconds(15).UtcDateTime, await e.DueOf("player:governor:10001"));

        e.Refresher.Rule = null;
        await e.Job.RunOnceAsync(T0.AddSeconds(15), default);
        Assert.Equal(batchKey, e.Refresher.Calls[^1]); // the same call again, still booked as free
    }

    [Fact]
    public async Task With_the_api_switched_off_a_list_of_players_uses_up_no_more_than_one_request_of_the_budget()
    {
        using var e = new Env();
        await e.Configure(PlayersOnly);
        e.Refresher.Rule = _ => new(MightPulseStatus.Unavailable, ErrorCode: "api_off");
        await e.Job.EnqueueAsync(PlayerKeys(50), T0);

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
    }

    [Fact]
    public async Task Due_free_follow_up_precedes_never_attempted_work()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 1,
        });
        await e.Job.EnqueueAsync(["alliance:1241:NEW", "alliance:1241:FUP"], T0.AddMinutes(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 2, last_attempt_utc = @attempt, last_outcome = 'queued', followup_resource = @key, followup_until_utc = @expires WHERE resource_key = @key",
            new { attempt = T0.AddMinutes(-2).UtcDateTime, expires = T0.AddMinutes(8).UtcDateTime, key = "alliance:1241:FUP" }
        );

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["alliance:1241:FUP"], e.Refresher.Calls);
    }

    [Fact]
    public async Task Expired_follow_up_yields_to_never_attempted_work()
    {
        using var e = new Env();
        await e.Configure(s => Home(s) with
        {
            CrawlerScope = CrawlerScope.List,
            CrawlerKingdoms = [],
            CrawlerMaxCallsPerMinute = 1,
        });
        await e.Job.EnqueueAsync(["alliance:1241:NEW", "alliance:1241:FUP"], T0.AddMinutes(-1));
        await e.Db.ExecuteAsync(
            "UPDATE crawl_queue SET queue_class = 2, last_attempt_utc = @attempt, last_outcome = 'queued', followup_resource = @key, followup_until_utc = @expires WHERE resource_key = @key",
            new { attempt = T0.AddMinutes(-11).UtcDateTime, expires = T0.AddMinutes(-1).UtcDateTime, key = "alliance:1241:FUP" }
        );

        Assert.Equal(1, await e.Job.RunOnceAsync(T0, default));
        Assert.Equal(["alliance:1241:NEW"], e.Refresher.Calls);
        Assert.Equal(
            "expired",
            await e.Db.QuerySingleOrDefaultAsync<string>(
                "SELECT last_outcome FROM crawl_queue WHERE resource_key = @key",
                new { key = "alliance:1241:FUP" }
            )
        );
    }

    [Fact]
    public async Task Crawler_page_saves_validates_and_clears_the_queue_when_the_scope_changes()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/crawler")).StatusCode);
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var job = f.Services.GetRequiredService<CrawlerJob>();
        await job.EnqueueAsync(["kingdom:9"], DateTimeOffset.UtcNow);

        Dictionary<string, string> Form(string scope, string kingdoms) =>
            new()
            {
                ["scope"] = scope,
                ["kingdoms"] = kingdoms,
                ["intervalHours"] = "6",
                ["priorityAfterFetchHours"] = "336",
                ["priorityAfterOverdueHours"] = "24",
                ["maxCallsPerDay"] = "3000",
                ["maxCallsPerMinute"] = "30",
                ["tickSeconds"] = "20",
                ["alliancesPerKingdom"] = "50",
                ["kingdomPageSize"] = "24",
                ["parallelism"] = "4",
                ["retryMinutes"] = "5",
                ["searchMinChars"] = "3",
                ["searchMaxResults"] = "40",
                ["searchSuggestResults"] = "8",
                ["refreshStored"] = "true",
            };

        var bad = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/settings", Form("List", "abc"));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"Kingdoms\"", await bad.Content.ReadAsStringAsync());

        var invalidPriority = Form("List", "2585");
        invalidPriority["priorityAfterOverdueHours"] = "8761";
        var invalid = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/settings", invalidPriority);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("PriorityAfterOverdue", await invalid.Content.ReadAsStringAsync());

        var ok = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/settings", Form("List", "2585, 1241 2585"));
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var s = await settings.GetAsync();
        Assert.Equal(CrawlerScope.List, s.CrawlerScope);
        Assert.Equal([2585, 1241], s.CrawlerKingdoms);
        Assert.Equal(6, s.CrawlerIntervalHours);
        Assert.Equal(336, s.CrawlerPriorityAfterFetchHours);
        Assert.Equal(24, s.CrawlerPriorityAfterOverdueHours);
        Assert.Equal(3, s.SearchMinChars);
        Assert.True(s.CrawlerRefreshStored);
        Assert.False(s.CrawlerEnabled);
        Assert.Equal(0, await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crawl_queue"));

        var page = await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-crawler-state=\"off\"", page);
        Assert.Contains("2585, 1241", page);
    }
}
