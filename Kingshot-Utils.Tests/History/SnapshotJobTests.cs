using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.History;

public class SnapshotJobTests : IClassFixture<SiteFactory>
{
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

    /// <summary>Records every resource asked for and logs it as a background call; stores nothing.</summary>
    private sealed class RecordingRefresher(IMySqlDb db) : IMightPulseRefresher
    {
        public List<MightPulseResource> Asked { get; } = [];

        /// <summary>How many more players the keys have room for this minute; a longer list is refused without a call.</summary>
        public int PlayerRoom { get; set; } = int.MaxValue;

        /// <summary>Refuses everything with this code, as the client does without a key, at the daily reserve or in cached-only mode.</summary>
        public string? RefuseAll { get; set; }

        /// <summary>The next list that has room fails with an exception, as when its answer cannot be saved.</summary>
        public bool FailNextList { get; set; }

        /// <summary>The kind of resource there is no request left for this minute.</summary>
        public Type? NoRoomFor { get; set; }

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public async Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            if (RefuseAll is { } code)
                return new MightPulseResult<object>(
                    code == "circuit_open" ? MightPulseStatus.Unavailable : MightPulseStatus.QuotaExhausted,
                    ErrorCode: code
                );
            if (r.GetType() == NoRoomFor)
                return new MightPulseResult<object>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room");
            if (r is PlayersBatchResource batch)
            {
                if (batch.Ids.Count > PlayerRoom)
                    return new MightPulseResult<object>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room");
                PlayerRoom -= batch.Ids.Count;
                if (FailNextList)
                {
                    FailNextList = false;
                    throw new InvalidOperationException("The answer could not be saved.");
                }
            }
            Asked.Add(r);
            await db.ExecuteAsync(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status) VALUES (UTC_TIMESTAMP(6), @source, 'x', @key, 'NotFound')",
                new { source = ApiCallSource.Now, key = r.Key },
                ct
            );
            return new MightPulseResult<object>(MightPulseStatus.NotFound);
        }
    }

    private static readonly DateTimeOffset Nov14At3 = new(2026, 11, 14, 3, 0, 0, TimeSpan.Zero);
    private const long HomeAid = 100;

    private readonly IMySqlDb _db;
    private readonly ISettings _catalog;
    private readonly FakeSettings _settings = new()
    {
        Current = new SiteSettings { HomeKingdomId = 1241, HomeAllianceTag = "NAM" },
    };
    private readonly RecordingRefresher _refresher;
    private readonly SnapshotJob _job;

    public SnapshotJobTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        _catalog = f.Services.GetRequiredService<ISettings>();
        foreach (var t in SnapshotRecorderTests.Tables.Append("watchlist").Append("api_calls").Append("stored_resources"))
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        _db.ExecuteAsync("DELETE FROM crawl_state WHERE name LIKE 'snapshot.%'").GetAwaiter().GetResult();
        _refresher = new RecordingRefresher(_db);
        _job = NewJob();
    }

    private SnapshotJob NewJob() =>
        new(
            _refresher,
            new StoredResourceStore(_db),
            new HistoryStore(_db),
            new WatchlistStore(_db, TimeProvider.System),
            _settings,
            new FakeTimeProvider(Nov14At3),
            callLog: new ApiCallLog(_db, _settings, TimeProvider.System, new SummaryCache(TimeProvider.System))
        );

    private IEnumerable<string> AllianceKeys => _refresher.Asked.OfType<AllianceResource>().Select(r => r.Key);

    private IEnumerable<string> BatchIds => _refresher.Asked.OfType<PlayersBatchResource>().SelectMany(r => r.Ids);

    [Fact]
    public async Task Does_nothing_before_the_snapshot_hour_or_when_switched_off()
    {
        await _job.RunOnceAsync(Nov14At3.AddHours(-1).AddMinutes(-1), default); // 01:59

        _settings.Current = _settings.Current with { SnapshotJobEnabled = false };
        await _job.RunOnceAsync(Nov14At3, default);

        Assert.Empty(_refresher.Asked);
    }

    [Fact]
    public async Task Snapshots_home_and_watched_alliances_once_a_day()
    {
        await new WatchlistStore(_db, TimeProvider.System).AddAllianceAsync(1241, "ABC", 2, null);

        await _job.RunOnceAsync(Nov14At3, default);
        await _job.RunOnceAsync(Nov14At3.AddMinutes(1), default);
        Assert.Equal(["alliance:1241:NAM", "alliance:1241:ABC"], AllianceKeys);

        // A restart the same day does not repeat a finished day.
        await NewJob().RunOnceAsync(Nov14At3.AddHours(2), default);
        Assert.Equal(2, AllianceKeys.Count());

        await _job.RunOnceAsync(Nov14At3.AddDays(1), default);
        Assert.Equal(4, AllianceKeys.Count());
    }

    [Fact]
    public async Task Skips_what_was_already_recorded_today()
    {
        await HistoryStoreTests.SeedAlliance(_db, HomeAid, new DateOnly(2026, 11, 14), "NAM", 5);
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(70, 7, null);
        await HistoryStoreTests.SeedPlayer(_db, 7, new DateOnly(2026, 11, 14), 1, gid: 70);

        await _job.RunOnceAsync(Nov14At3, default);

        Assert.Empty(_refresher.Asked);
    }

    [Fact]
    public async Task Watched_players_are_fetched_in_batches()
    {
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(70, null, null);
        _settings.Current = _settings.Current with { HomeAllianceTag = null };

        await _job.RunOnceAsync(Nov14At3, default);

        Assert.Equal(["70"], BatchIds);
    }

    [Fact]
    public async Task Players_no_key_has_room_for_go_out_in_smaller_lists_and_the_rest_on_the_next_tick()
    {
        var watchlist = new WatchlistStore(_db, TimeProvider.System);
        for (var id = 71; id <= 80; id++)
            await watchlist.AddPlayerAsync(id, null, null);
        _settings.Current = _settings.Current with { HomeAllianceTag = null };

        _refresher.PlayerRoom = 6;
        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Equal(6, BatchIds.Count());
        Assert.Null(await new HistoryStore(_db).LastJobDayAsync(default)); // four players are still missing

        _refresher.PlayerRoom = 60;
        await _job.RunOnceAsync(Nov14At3.AddMinutes(1), default);
        Assert.Equal(Enumerable.Range(71, 10).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)), BatchIds.Order());
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
    }

    [Fact]
    public async Task An_alliance_or_kingdom_with_no_request_left_this_minute_is_asked_for_on_the_next_tick()
    {
        var job = new SnapshotJob(
            _refresher,
            new StoredResourceStore(_db),
            new HistoryStore(_db),
            new WatchlistStore(_db, TimeProvider.System),
            _settings,
            new FakeTimeProvider(Nov14At3),
            catalog: _catalog,
            targets: new Kingshot_Utils.Features.Intel.Targets.TargetStore(_db, new FakeTimeProvider(Nov14At3))
        );

        _refresher.NoRoomFor = typeof(AllianceResource);
        await job.RunOnceAsync(Nov14At3, default);
        Assert.Empty(_refresher.Asked);

        _refresher.NoRoomFor = typeof(KingdomResource);
        await job.RunOnceAsync(Nov14At3.AddMinutes(1), default);
        Assert.Equal(["alliance:1241:NAM"], _refresher.Asked.Select(r => r.Key));
        Assert.Null(await new HistoryStore(_db).LastJobDayAsync(default));

        _refresher.NoRoomFor = null;
        await job.RunOnceAsync(Nov14At3.AddMinutes(2), default);
        Assert.Equal(["alliance:1241:NAM", "kingdom:1241"], _refresher.Asked.Select(r => r.Key));
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
    }

    [Fact]
    public async Task Players_after_a_list_that_failed_are_still_asked_for_the_same_day()
    {
        var watchlist = new WatchlistStore(_db, TimeProvider.System);
        for (var id = 71; id <= 80; id++)
            await watchlist.AddPlayerAsync(id, null, null);
        _settings.Current = _settings.Current with { HomeAllianceTag = null };

        _refresher.PlayerRoom = 6; // two lists of five
        _refresher.FailNextList = true;
        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Null(await new HistoryStore(_db).LastJobDayAsync(default));

        _refresher.PlayerRoom = 60;
        await _job.RunOnceAsync(Nov14At3.AddMinutes(1), default);
        Assert.Equal(5, BatchIds.Count()); // the failed list was paid for and is not sent again
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
    }

    [Theory]
    [InlineData("NAM")]
    [InlineData(null)]
    public async Task A_short_pause_of_the_api_does_not_end_the_day(string? homeAlliance)
    {
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(70, null, null);
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(71, null, null);
        _settings.Current = _settings.Current with { HomeAllianceTag = homeAlliance };

        _refresher.RefuseAll = "circuit_open"; // every key rests for two minutes after five failures in a row
        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Null(await new HistoryStore(_db).LastJobDayAsync(default));

        _refresher.RefuseAll = null;
        await _job.RunOnceAsync(Nov14At3.AddMinutes(2), default);
        Assert.Equal(["70", "71"], BatchIds.Order());
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
    }

    [Theory]
    [InlineData("cached_only")]
    [InlineData("no_key")]
    public async Task A_day_with_no_calls_allowed_at_all_is_finished_not_retried_every_minute(string code)
    {
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(70, null, null);
        await new WatchlistStore(_db, TimeProvider.System).AddPlayerAsync(71, null, null);
        _refresher.RefuseAll = code;

        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
    }

    [Fact]
    public async Task Linked_players_are_snapshotted_unless_switched_off()
    {
        await _db.ExecuteAsync("DELETE FROM governor_links");
        var userId = await _db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Linked', REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        var links = new Kingshot_Utils.Features.Accounts.GovernorLinkStore(_db, TimeProvider.System, new NoEvents());
        await links.LinkAsync(userId, "71");
        _settings.Current = _settings.Current with { HomeAllianceTag = null, SnapshotLinkedPlayers = false };
        SnapshotJob Job() =>
            new(
                _refresher,
                new StoredResourceStore(_db),
                new HistoryStore(_db),
                new WatchlistStore(_db, TimeProvider.System),
                _settings,
                new FakeTimeProvider(Nov14At3),
                callLog: new ApiCallLog(_db, _settings, TimeProvider.System, new SummaryCache(TimeProvider.System)),
                links: links
            );

        await Job().RunOnceAsync(Nov14At3, default);
        Assert.Empty(BatchIds);

        _settings.Current = _settings.Current with { SnapshotLinkedPlayers = true };
        await Job().RunOnceAsync(Nov14At3.AddDays(1), default); // the job runs once a day
        Assert.Equal(["71"], BatchIds);
    }

    [Fact]
    public async Task Departed_members_are_followed_for_30_days()
    {
        await HistoryStoreTests.SeedAlliance(_db, HomeAid, new DateOnly(2026, 11, 10), "NAM", 5);
        await HistoryStoreTests.SeedRoster(_db, HomeAid, new DateOnly(2026, 11, 1), true, 1, 2);
        await HistoryStoreTests.SeedRoster(_db, HomeAid, new DateOnly(2026, 11, 10), true, 1);
        await HistoryStoreTests.SeedPlayer(_db, 1, new DateOnly(2026, 11, 10), 10, gid: 10);
        await HistoryStoreTests.SeedPlayer(_db, 2, new DateOnly(2026, 11, 1), 20, gid: 20);

        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Equal(["20"], BatchIds);

        _refresher.Asked.Clear();
        await _job.RunOnceAsync(new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero), default);
        Assert.Empty(BatchIds);
    }

    [Fact]
    public async Task Stops_at_the_background_budget_and_resumes_without_refetching()
    {
        await new WatchlistStore(_db, TimeProvider.System).AddAllianceAsync(1241, "ABC", 2, null);
        _settings.Current = _settings.Current with { BackgroundMaxCallsPerDay = 1 };

        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Equal(["alliance:1241:NAM"], AllianceKeys);
        Assert.Null(await new HistoryStore(_db).LastJobDayAsync(default));

        _settings.Current = _settings.Current with { BackgroundMaxCallsPerDay = 100 };
        await _job.RunOnceAsync(Nov14At3.AddMinutes(1), default);
        Assert.Equal(["alliance:1241:NAM", "alliance:1241:ABC"], AllianceKeys);
        Assert.Equal(new DateOnly(2026, 11, 14), await new HistoryStore(_db).LastJobDayAsync(default));
        Assert.All(await _db.QueryAsync<string>("SELECT source FROM api_calls"), s => Assert.Equal(ApiCallSource.SnapshotJob, s));
    }

    [Fact]
    public async Task Prunes_past_retention_and_keeps_all_when_zero()
    {
        _settings.Current = new SiteSettings { SnapshotRetentionDays = 0 };
        await HistoryStoreTests.SeedPlayer(_db, 1, new DateOnly(2025, 1, 1), 10);
        await _job.RunOnceAsync(Nov14At3, default);
        Assert.Equal(1, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));

        _settings.Current = new SiteSettings { SnapshotRetentionDays = 365 };
        await _job.RunOnceAsync(Nov14At3.AddDays(1), default);
        Assert.Equal(0, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));
    }

    private sealed class NoEvents : Kingshot_Utils.DomainEvents.IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : Kingshot_Utils.DomainEvents.IDomainEvent => Task.CompletedTask;
    }
}
