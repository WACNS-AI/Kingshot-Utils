using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>"Load it now": the daily caps hold under concurrent requests and one account cannot use the whole cap. Needs MySQL.</summary>
public sealed class ScheduleFetchServiceTests : IClassFixture<SiteFactory>
{
    /// <summary>Logs one schedule-fetch call per refresh, like the real client, after a short pause so concurrent fetches overlap.</summary>
    private sealed class CountingRefresher(IMySqlDb db) : IMightPulseRefresher
    {
        private int _calls;

        public int Calls => _calls;

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public async Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(20, ct);
            await db.ExecuteAsync(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status) VALUES (UTC_TIMESTAMP(6), @source, 'events', @key, 'NotFound')",
                new { source = ApiCallSource.Now, key = r.Key },
                ct
            );
            return new MightPulseResult<object>(MightPulseStatus.NotFound);
        }
    }

    private readonly SiteFactory _f;

    public ScheduleFetchServiceTests(SiteFactory f)
    {
        _f = f;
        f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM api_calls").GetAwaiter().GetResult();
    }

    private async Task<(ScheduleFetchService Service, CountingRefresher Refresher)> MakeAsync(int cap, int perUser)
    {
        var sp = _f.Services;
        var settings = sp.GetRequiredService<ISettings>();
        await settings.SetAsync("schedule.fetch_max_per_day", cap.ToString(System.Globalization.CultureInfo.InvariantCulture), null);
        await settings.SetAsync("schedule.fetch_max_per_user_per_day", perUser.ToString(System.Globalization.CultureInfo.InvariantCulture), null);
        await settings.SetAsync("schedule.fetch_enabled", "true", null);
        var db = sp.GetRequiredService<IMySqlDb>();
        var refresher = new CountingRefresher(db);
        var log = new ApiCallLog(db, sp.GetRequiredService<ISiteSettingsService>(), TimeProvider.System, new SummaryCache(TimeProvider.System));
        return (new ScheduleFetchService(sp.GetRequiredService<IMightPulseClient>(), refresher, log, settings, TimeProvider.System), refresher);
    }

    [Fact]
    public async Task Concurrent_loads_cannot_overshoot_the_daily_cap()
    {
        var (service, refresher) = await MakeAsync(cap: 3, perUser: 1000);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => service.FetchAsync(900_001 + i, 100 + i, default)));

        Assert.Equal(3, refresher.Calls);
        Assert.Equal(7, outcomes.Count(o => o == ScheduleFetchOutcome.CapReached));
    }

    [Fact]
    public async Task One_account_cannot_use_more_than_its_own_daily_limit()
    {
        var (service, refresher) = await MakeAsync(cap: 300, perUser: 2);

        var outcomes = new List<ScheduleFetchOutcome>();
        for (var i = 0; i < 5; i++)
            outcomes.Add(await service.FetchAsync(900_001 + i, 7, default));
        var other = await service.FetchAsync(900_100, 8, default);

        Assert.Equal(3, outcomes.Count(o => o == ScheduleFetchOutcome.CapReached));
        Assert.Equal(ScheduleFetchOutcome.Unreachable, other);
        Assert.Equal(3, refresher.Calls);
    }
}
