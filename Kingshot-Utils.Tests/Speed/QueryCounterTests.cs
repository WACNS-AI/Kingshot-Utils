using Kingshot_Utils.Tests.Pages;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

public sealed class QueryCounterTests(SpeedSite env, ITestOutputHelper output) : IClassFixture<SpeedSite>
{
    private static readonly RouteSample Events = RouteCatalog.All.Single(s => s.Template == "events");

    [Fact]
    public async Task A_seeded_page_counts_the_queries_of_its_own_database()
    {
        using var counter = QueryCounter.Start(env.DatabaseName);

        var queries = await counter.CountedAsync(() => SiteWriters.FlushAsync(env), () => PageProbe.OpenAsync(env, Events));

        output.WriteLine($"QUERIES|events|{queries}");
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
}
