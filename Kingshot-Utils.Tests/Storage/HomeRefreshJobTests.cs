using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class HomeRefreshJobTests : IClassFixture<SiteFactory>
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

    private sealed class RecordingRefresher : IMightPulseRefresher
    {
        public List<string> Keys { get; } = [];
        public List<(CallPriority P, long? U)> Meta { get; } = [];

        /// <summary>By default nothing is stored: attempts alone must pace the job.</summary>
        public MightPulseResult<object> Answer { get; set; } = new(MightPulseStatus.NotFound);

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            Keys.Add(r.Key);
            Meta.Add((p, userId));
            return Task.FromResult(Answer);
        }
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly string[] All = ["kingdom:42", "alliance:42:ABC", "kvk:42", "kvkscores:42", "events:42"];
    private readonly FakeTimeProvider _time = new(T0);
    private readonly FakeSettings _settings = new()
    {
        Current = new SiteSettings { HomeKingdomId = 42, HomeAllianceTag = "ABC" },
    };
    private readonly RecordingRefresher _refresher = new();
    private readonly IMySqlDb _db;
    private readonly HomeRefreshJob _job;

    public HomeRefreshJobTests(SiteFactory site)
    {
        _db = site.Services.GetRequiredService<IMySqlDb>();
        _db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _db.ExecuteAsync("DELETE FROM refresh_log").GetAwaiter().GetResult();
        _job = new HomeRefreshJob(_refresher, new StoredResourceStore(_db), _settings, _db, _time);
    }

    private sealed class Follower : Kingshot_Utils.Jobs.IJobLeadership
    {
        public Task<bool> IsLeaderAsync(CancellationToken ct) => Task.FromResult(false);
    }

    [Fact]
    public async Task Home_job_does_nothing_on_a_follower()
    {
        var job = new HomeRefreshJob(_refresher, new StoredResourceStore(_db), _settings, _db, _time, leadership: new Follower());

        await job.RunOnceAsync(T0, default);

        Assert.Empty(_refresher.Keys);
    }

    [Fact]
    public async Task Home_job_refreshes_scores_every_5_minutes_and_rest_hourly()
    {
        _settings.Current = _settings.Current with { HomeScoresIdleMinutes = 5 }; // scores on a 5-minute beat whether or not a KvK runs
        await _job.RunOnceAsync(T0, default);
        Assert.Equal(All.Order(), _refresher.Keys.Order());
        Assert.All(_refresher.Meta, m => Assert.Equal((CallPriority.Background, (long?)null), m));

        _refresher.Keys.Clear();
        await _job.RunOnceAsync(T0.AddMinutes(4), default);
        Assert.Empty(_refresher.Keys);

        await _job.RunOnceAsync(T0.AddMinutes(5), default);
        Assert.Equal(["kvkscores:42"], _refresher.Keys);

        _refresher.Keys.Clear();
        await _job.RunOnceAsync(T0.AddMinutes(60), default);
        Assert.Equal(All.Order(), _refresher.Keys.Order());
    }

    [Fact]
    public async Task Home_data_with_no_request_left_this_minute_is_asked_for_on_the_next_tick()
    {
        _settings.Current = _settings.Current with { HomeScoresIdleMinutes = 5 };
        _refresher.Answer = new(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room");
        await _job.RunOnceAsync(T0, default);

        _refresher.Keys.Clear();
        _refresher.Answer = new(MightPulseStatus.NotFound);
        await _job.RunOnceAsync(T0.AddMinutes(1), default);
        Assert.Equal(All.Order(), _refresher.Keys.Order());

        _refresher.Keys.Clear();
        await _job.RunOnceAsync(T0.AddMinutes(2), default);
        Assert.Empty(_refresher.Keys);
    }

    [Fact]
    public async Task Home_job_uses_stored_fetch_time_so_restarts_catch_up()
    {
        _settings.Current = _settings.Current with { HomeScoresIdleMinutes = 5 };
        var store = new StoredResourceStore(_db);
        foreach (var key in All)
            await store.SaveAsync(new StoredCopy(key, "{}", MightPulseStatus.Ok, T0.AddMinutes(-2), 0, null, null));

        await _job.RunOnceAsync(T0, default);
        Assert.Empty(_refresher.Keys); // everything was fetched 2 minutes ago

        await _job.RunOnceAsync(T0.AddMinutes(3), default);
        Assert.Equal(["kvkscores:42"], _refresher.Keys);
    }

    [Fact]
    public async Task Home_job_does_nothing_without_home_kingdom()
    {
        _settings.Current = new SiteSettings();
        await _job.RunOnceAsync(T0, default);
        Assert.Empty(_refresher.Keys);
    }

    [Fact]
    public async Task Home_job_skips_alliance_without_tag()
    {
        _settings.Current = new SiteSettings { HomeKingdomId = 42 };
        await _job.RunOnceAsync(T0, default);
        Assert.DoesNotContain(_refresher.Keys, k => k.StartsWith("alliance:"));
        Assert.Equal(4, _refresher.Keys.Count);
        Assert.Equal(4, HomeRefreshJob.HomeResources(42, null).Count);
        Assert.Equal(All.Order(), HomeRefreshJob.HomeResources(42, "ABC").Select(r => r.Key).Order());
    }

    private Task InsertLog(DateTimeOffset at) =>
        _db.ExecuteAsync(
            "INSERT INTO refresh_log (resource_key, user_id, ip, is_owner, requested_utc, outcome) VALUES ('kingdom:1', NULL, NULL, 0, @t, 'ok')",
            new { t = at.UtcDateTime }
        );

    [Fact]
    public async Task Home_job_prunes_old_refresh_log()
    {
        _settings.Current = new SiteSettings { RefreshLogRetentionDays = 10 };
        await InsertLog(T0.AddDays(-11));
        await InsertLog(T0.AddDays(-9));

        await _job.RunOnceAsync(T0, default);
        Assert.Equal(1, await _db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log"));

        // Once a day: a row that ages out within the day waits for the next prune.
        await InsertLog(T0.AddDays(-12));
        await _job.RunOnceAsync(T0.AddHours(2), default);
        Assert.Equal(2, await _db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log"));
        await _job.RunOnceAsync(T0.AddHours(25), default);
        Assert.Equal(0, await _db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log"));
    }

    private static string Scores(DateTimeOffset begin, DateTimeOffset end) =>
        JsonSerializer.Serialize(
            new KvkScoresDto
            {
                Ok = true,
                Days =
                [
                    new KvkDayScoreDto
                    {
                        Day = 1,
                        Status = "Ongoing",
                        BeginTs = begin.ToUnixTimeSeconds(),
                        EndTs = end.ToUnixTimeSeconds(),
                    },
                ],
            },
            MightPulseJson.Options
        );

    [Fact]
    public async Task Kvk_scores_follow_the_battle_days_and_idle_otherwise()
    {
        var store = new StoredResourceStore(_db);
        foreach (var key in All)
            await store.SaveAsync(
                new StoredCopy(
                    key,
                    key == "kvkscores:42" ? Scores(T0.AddHours(-1), T0.AddHours(23)) : "{}",
                    MightPulseStatus.Ok,
                    T0,
                    0,
                    null,
                    null
                )
            );

        await _job.RunOnceAsync(T0.AddMinutes(5), default);
        Assert.Equal(["kvkscores:42"], _refresher.Keys); // a battle day is running: every 5 minutes

        // After the day (and the 60-minute grace): every 360 minutes from the last attempt.
        _refresher.Keys.Clear();
        var after = T0.AddHours(24).AddMinutes(1);
        await store.SaveAsync(
            new StoredCopy(
                "kvkscores:42",
                Scores(T0.AddHours(-1), T0.AddHours(23)),
                MightPulseStatus.Ok,
                after.AddMinutes(-10),
                0,
                null,
                null
            )
        );
        await _job.RunOnceAsync(after, default);
        Assert.DoesNotContain("kvkscores:42", _refresher.Keys);
        await _job.RunOnceAsync(after.AddMinutes(351), default);
        Assert.Contains("kvkscores:42", _refresher.Keys);
    }

    [Fact]
    public async Task Idle_zero_never_asks_for_scores_outside_a_kvk()
    {
        _settings.Current = _settings.Current with { HomeScoresIdleMinutes = 0 };
        await _job.RunOnceAsync(T0, default);
        Assert.DoesNotContain("kvkscores:42", _refresher.Keys);
        Assert.Contains("kingdom:42", _refresher.Keys);
    }

    [Fact]
    public async Task Home_job_stops_at_the_background_daily_budget()
    {
        _settings.Current = _settings.Current with { BackgroundMaxCallsPerDay = 2 };
        await _db.ExecuteAsync("DELETE FROM api_calls");
        var today = DateTime.UtcNow;
        for (var i = 0; i < 2; i++)
            await _db.ExecuteAsync(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status) VALUES (@today, 'auto', 'player', 'player:governor:1', 'Ok')",
                new { today }
            );

        var job = new HomeRefreshJob(
            _refresher,
            new StoredResourceStore(_db),
            _settings,
            _db,
            _time,
            null,
            new ApiCallLog(_db, _settings, TimeProvider.System, new SummaryCache(TimeProvider.System))
        );
        await job.RunOnceAsync(T0, default);
        Assert.Empty(_refresher.Keys);
        await _db.ExecuteAsync("DELETE FROM api_calls");
    }
}
