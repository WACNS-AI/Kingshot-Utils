using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The "Slowest routes" report: nearest-rank percentiles per route template over the request-log window.</summary>
public class RouteLatencyTests
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static TrafficQuery LastHour() => new(Now.AddHours(-1), Now.AddHours(1));

    /// <summary>Inserts one request-log row per duration, all for <paramref name="route"/> at <paramref name="utc"/>.</summary>
    private static async Task Insert(SiteFactory f, string? route, IEnumerable<int> durationsMs, DateTime? utc = null)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var ms in durationsMs)
            await db.ExecuteAsync(
                "INSERT INTO request_log (utc, method, path, status, duration_ms, device, route) "
                    + "VALUES (@utc, 'GET', '/x', 200, @ms, 'desktop', @route)",
                new
                {
                    utc = utc ?? Now,
                    ms,
                    route,
                }
            );
    }

    private static Task<IReadOnlyList<RouteLatency>> Report(SiteFactory f, TrafficQuery? q = null) =>
        f.Services.GetRequiredService<TrafficStats>().RouteLatencyAsync(q ?? LastHour());

    private static async Task SaveSettings(SiteFactory f, Func<SiteSettings, SiteSettings> change)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    [Fact]
    public async Task Percentiles_are_nearest_rank_over_the_route_durations()
    {
        using var f = new SiteFactory();
        await Insert(f, "players/{id}", Enumerable.Range(1, 100));

        var route = Assert.Single(await Report(f));

        Assert.Equal(new RouteLatency("players/{id}", 100, 50, 95, 100), route);
    }

    [Fact]
    public async Task Routes_below_the_minimum_sample_count_are_left_out()
    {
        using var f = new SiteFactory();
        var min = (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RouteLatencyMinSamples;
        await Insert(f, "few", Enumerable.Repeat(3, min - 1));
        await Insert(f, "enough", Enumerable.Repeat(3, min));

        Assert.Equal(["enough"], (await Report(f)).Select(r => r.Route));
    }

    [Fact]
    public async Task Rows_without_a_route_are_left_out()
    {
        using var f = new SiteFactory();
        await Insert(f, null, Enumerable.Range(1, 40));

        Assert.Empty(await Report(f));
    }

    [Fact]
    public async Task Only_the_slowest_configured_number_of_routes_come_back_slowest_p95_first()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { RouteLatencyRows = 5, RouteLatencyMinSamples = 20 });
        // Seven routes of 20 requests each; route k has every request at k * 10 ms, so p95 rises with k.
        for (var k = 1; k <= 7; k++)
            await Insert(f, $"route-{k}", Enumerable.Repeat(k * 10, 20));

        var rows = await Report(f);

        Assert.Equal(["route-7", "route-6", "route-5", "route-4", "route-3"], rows.Select(r => r.Route));
        Assert.Equal(70, rows[0].P95Ms);
    }

    [Fact]
    public async Task Requests_outside_the_window_are_not_counted()
    {
        using var f = new SiteFactory();
        await Insert(f, "/route", Enumerable.Repeat(10, 20));
        await Insert(f, "/route", Enumerable.Repeat(999, 30), utc: Now.AddDays(-2));

        var route = Assert.Single(await Report(f));

        Assert.Equal(20, route.Samples);
        Assert.Equal(10, route.MaxMs);
    }
}
