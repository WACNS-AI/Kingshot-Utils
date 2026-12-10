using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Speed;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.History;

/// <summary>
/// The watchlist page reads its history in a fixed number of SQL commands, however many players and alliances are
/// watched, and shows the same rows in the same order as when each row had its own lookups.
/// </summary>
public sealed class WatchlistQueryCountTests : IDisposable
{
    private static DateOnly T => HistorySite.Today;

    private readonly SiteFactory _site = new();

    public void Dispose() => _site.Dispose();

    private T Get<T>()
        where T : notnull => _site.Services.GetRequiredService<T>();

    // Even rows are stored with their uid / aid, odd rows without (the page must look those up), and row 0 has no history.
    private async Task WatchAsync(int from, int to)
    {
        var db = Get<Kingshot_Utils.Data.IMySqlDb>();
        var store = Get<WatchlistStore>();
        for (var i = from; i < to; i++)
        {
            if (i == 0)
            {
                await store.AddPlayerAsync(9000, null, null);
                await store.AddAllianceAsync(1241, "NONE", null, null);
                continue;
            }

            await HistoryStoreTests.SeedPlayer(db, 500 + i, T.AddDays(-7), 1_000_000 + i * 100_000, gid: 100 + i, name: $"Player{i}");
            await HistoryStoreTests.SeedPlayer(db, 500 + i, T, 2_000_000 + i * 300_000, gid: 100 + i, name: $"Player{i}");
            await HistoryStoreTests.SeedAlliance(db, 700 + i, T.AddDays(-7), $"AL{i}", 10_000 * i, name: $"Alliance{i}");
            await HistoryStoreTests.SeedAlliance(db, 700 + i, T, $"AL{i}", 25_000 * i, name: $"Alliance{i}");
            await store.AddPlayerAsync(100 + i, i % 2 == 0 ? 500 + i : null, null);
            await store.AddAllianceAsync(1241, $"AL{i}", i % 2 == 0 ? 700 + i : null, null);
        }
    }

    private async Task FlushWritersAsync()
    {
        await Get<RequestLogWriter>().FlushAsync();
        await Get<SiteRequestLog>().FlushAsync();
        await Get<ApiCallLog>().FlushAsync();
        await Get<DbLogWriter>().FlushAsync();
        await Get<ResourceViews>().FlushAsync();
    }

    private async Task<(int Queries, string Html)> OpenAsync(QueryCounter counter)
    {
        var html = "";
        var queries = await counter.CountedAsync(
            FlushWritersAsync,
            async () =>
            {
                using var client = _site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                var res = await client.GetAsync("/watchlist/featured");
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                html = await res.Content.ReadAsStringAsync();
            }
        );
        return (queries, html);
    }

    /// <summary>Each watched row as the visitor reads it: its text with the markup and spacing taken out.</summary>
    private static List<string> Rows(string html, string kind)
    {
        var section = Regex.Match(html, $"<section[^>]*data-watchlist=\"{kind}\".*?</section>", RegexOptions.Singleline).Value;
        return Regex
            .Matches(section, "<div class=\"k-watch-item\">(.*?)</div>", RegexOptions.Singleline)
            .Select(m => Regex.Replace(Regex.Replace(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), "<[^>]+>", " "), @"\s+", " ").Trim())
            .ToList();
    }

    [Fact]
    public async Task Rows_and_order_do_not_change_and_the_query_count_does_not_grow_with_the_rows()
    {
        using var counter = QueryCounter.Start(new MySqlConnectionStringBuilder(_site.DefaultConnectionString).Database);

        await OpenAsync(counter); // the first request of a site also loads settings and access rules; not what is measured
        await WatchAsync(0, 3);
        var (few, fewHtml) = await OpenAsync(counter);
        await WatchAsync(3, 10);
        var (many, manyHtml) = await OpenAsync(counter);

        Assert.Equal(3, Rows(fewHtml, "player").Count);
        var players = Rows(manyHtml, "player");
        var alliances = Rows(manyHtml, "alliance");
        Assert.Equal(10, players.Count);
        Assert.Equal(10, alliances.Count);
        // The first row has no history: the governor ID stands in for the name and the power is not available.
        Assert.Contains("9000", players[0]);
        Assert.DoesNotContain("Player", players[0]);
        Assert.Contains("[NONE]", alliances[0]);
        for (var i = 1; i < 10; i++)
        {
            Assert.Contains($"Player{i}", players[i]);
            Assert.Contains($"[AL{i}]", alliances[i]);
            Assert.Contains($"Alliance{i}", alliances[i]);
        }

        // The 7-day change and the latest power as the page prints them.
        Assert.Equal("P Player1 Power 2.3M · Up +1.2M", players[1]);
        Assert.Equal("P Player9 Power 4.7M · Up +2.8M", players[9]);
        Assert.Equal("A [AL1] Alliance1 #1241 · Power 25K · Up +15K", alliances[1]);
        Assert.Equal("A [AL9] Alliance9 #1241 · Power 225K · Up +135K", alliances[9]);

        Assert.Equal(few, many);
        Assert.True(many <= 12, $"the watchlist ran {many} SQL commands for 10 players and 10 alliances");
    }
}
