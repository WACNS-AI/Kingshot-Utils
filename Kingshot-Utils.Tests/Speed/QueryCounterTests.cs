using System.Diagnostics;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

public sealed class QueryCounterTests(SpeedSite env, ITestOutputHelper output) : IClassFixture<SpeedSite>
{
    private static readonly RouteSample Events = RouteCatalog.All.Single(s => s.Template == "schedule");
    private static readonly RouteSample Logs = RouteCatalog.All.Single(s => s.Template == "admin/logs");

    [Fact]
    public async Task A_seeded_page_counts_the_queries_of_its_own_database()
    {
        using var counter = QueryCounter.Start(env.DatabaseName);

        var queries = await counter.CountedAsync(() => SiteWriters.FlushAsync(env), () => PageProbe.OpenAsync(env, Events));

        output.WriteLine($"QUERIES|schedule|{queries}");
        Assert.True(queries > 0, "the page ran no SQL command against the site's database");
    }

    [Fact]
    public async Task A_counter_for_another_database_stays_at_zero_while_the_site_serves()
    {
        using var other = QueryCounter.Start("kingshot_test_no_such_database");

        await PageProbe.OpenAsync(env, Events);
        await other.WaitForQuietAsync();

        Assert.Equal(0, other.Count);
    }

    [Fact]
    public async Task An_owner_page_counts_the_same_on_every_request()
    {
        using var counter = QueryCounter.Start(env.DatabaseName);

        // The owner frame reads its caches (the Needs-you badge among them) through the site's clock, which stands still.
        var counts = await PageProbe.RepeatedQueriesAsync(env, Logs, counter, 3);

        output.WriteLine($"QUERIES|admin/logs|{string.Join(",", counts)}");
        Assert.All(counts, n => Assert.Equal(counts[0], n));
    }

    [Fact]
    public async Task A_command_of_another_trace_in_the_window_is_not_counted()
    {
        using var counter = QueryCounter.Start(env.DatabaseName);
        var db = env.Site.Factory.Services.GetRequiredService<IMySqlDb>();
        var alone = await counter.CountedAsync(() => SiteWriters.FlushAsync(env), trace => PageProbe.OpenAsync(env, Events, trace));

        var withOthers = await counter.CountedAsync(
            () => SiteWriters.FlushAsync(env),
            async trace =>
            {
                await PageProbe.OpenAsync(env, Events, trace);
                // Another request's command: started under a trace of its own.
                using (new Activity("another request").SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom()).Start())
                    await db.QueryAsync<int>("SELECT 1");
                // A command of no request at all (a background lane): counted, as the lanes a request feeds are.
                await db.QueryAsync<int>("SELECT 2");
            }
        );

        Assert.Equal(alone + 1, withOthers);
        Assert.DoesNotContain("SELECT 1", counter.LastStatements);
        Assert.Contains("SELECT 2", counter.LastStatements);
    }
}
