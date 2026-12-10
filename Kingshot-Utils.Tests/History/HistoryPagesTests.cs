using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.History;

/// <summary>One site with a fake MightPulse client that serves the recorded player, alliance and kingdom.</summary>
public sealed class HistorySite : IDisposable
{
    public FakeMightPulseClient Fake { get; } = new();
    public SiteFactory Site { get; }

    public HistorySite()
    {
        Fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        Fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        Fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        Site = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(Fake));
    }

    public IMySqlDb Db => Site.Services.GetRequiredService<IMySqlDb>();

    public T Get<T>()
        where T : notnull => Site.Services.GetRequiredService<T>();

    public async Task ResetAsync()
    {
        foreach (var t in SnapshotRecorderTests.Tables.Append("watchlist"))
            await Db.ExecuteAsync($"DELETE FROM {t}");
        await Get<FeatureAccessStore>().SaveAsync(HistoryFeatures.View, Audiences.Everyone);
    }

    public async Task<(HttpStatusCode Status, string Html)> GetAsync(string url, string? culture = null)
    {
        using var client = Site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await client.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public void Dispose() => Site.Dispose();
}

public class HistoryPagesTests(HistorySite env) : IClassFixture<HistorySite>, IAsyncLifetime
{
    private const long Uid = 45100435; // player_full.json
    private const long Aid = 125000066; // alliance_full.json
    private static DateOnly T => HistorySite.Today;

    public Task InitializeAsync() => env.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static string Section(string html, string kind)
    {
        var m = Regex.Match(html, $"<section[^>]*data-history=\"{kind}\".*?</section>", RegexOptions.Singleline);
        Assert.True(m.Success, $"no {kind} history section");
        return m.Value;
    }

    /// <summary>The profile's own history section (S4-d): the chart, the former names and the change feed.</summary>
    private static string PlayerSection(string html)
    {
        var m = Regex.Match(html, "<section[^>]*data-player-history.*?</section>", RegexOptions.Singleline);
        Assert.True(m.Success, "no player history section");
        return m.Value;
    }

    private async Task SeedPlayerDays(int days, long start, long step, string tag = "ULU", string name = "ManOfSteel")
    {
        for (var i = days; i >= 0; i--)
            await HistoryStoreTests.SeedPlayer(
                env.Db,
                Uid,
                T.AddDays(-i),
                start + (days - i) * step,
                aid: 125000018,
                tag: tag,
                gid: 183828662,
                name: name
            );
    }

    [Fact]
    public async Task Player_page_shows_trend_and_changes()
    {
        await SeedPlayerDays(8, 1_000_000_000, 1_000_000);

        var (status, html) = await env.GetAsync("/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        var section = PlayerSection(html);
        Assert.Contains("<svg", section);
        Assert.Contains("dir=\"ltr\"", section);
        Assert.Contains("role=\"img\"", section);
        Assert.Contains("data-reveal=\"draw\"", section); // the line is drawn in by the reveal module
        Assert.Contains("data-reveal-line", section);
        Assert.Contains("<figure class=\"k-chart\"", section); // inside the chart frame, with its table
        Assert.Contains("k-chart-data", section);
    }

    [Fact]
    public async Task Player_page_lists_former_names()
    {
        await HistoryStoreTests.SeedPlayer(env.Db, Uid, T.AddDays(-5), 1, aid: 1, tag: "OLD", gid: 183828662, name: "Clark");
        await HistoryStoreTests.SeedPlayer(env.Db, Uid, T.AddDays(-1), 2, aid: 125000018, tag: "ULU", gid: 183828662, name: "ManOfSteel");

        var section = PlayerSection((await env.GetAsync("/players/183828662")).Html);

        Assert.Contains("data-player-aka", section);
        Assert.Contains("Clark", section);
    }

    [Fact]
    public async Task Player_page_without_history_shows_no_section()
    {
        await HistoryStoreTests.SeedPlayer(env.Db, Uid, T, 1, gid: 183828662);

        var (status, html) = await env.GetAsync("/players/183828662");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-history=", html);
    }

    [Fact]
    public async Task Alliance_tabs_list_joined_left_gainers_and_stallers()
    {
        // Members 34161186 (KungfuQwerty, in the fixture roster) and two made-up uids.
        const long stays = 34161186,
            left = 1,
            joined = 2,
            flat = 3;
        await HistoryStoreTests.SeedRoster(env.Db, Aid, T.AddDays(-10), true, stays, left, flat);
        await HistoryStoreTests.SeedRoster(env.Db, Aid, T, true, stays, joined, flat);
        for (var i = 31; i >= 0; i--)
        {
            var day = T.AddDays(-i);
            await HistoryStoreTests.SeedAlliance(env.Db, Aid, day, "NAM", 30_000_000_000 + (31 - i) * 1_000_000);
            await HistoryStoreTests.SeedPlayer(
                env.Db,
                stays,
                day,
                900_000_000 + (31 - i) * 2_000_000,
                aid: Aid,
                tag: "NAM",
                gid: 134423818,
                name: "KungfuQwerty"
            );
            await HistoryStoreTests.SeedPlayer(env.Db, flat, day, 500_000_000, aid: Aid, tag: "NAM", gid: 33, name: "Sleepy");
        }

        await HistoryStoreTests.SeedPlayer(env.Db, left, T.AddDays(-10), 5, aid: Aid, tag: "NAM", gid: 11, name: "Gone");
        await HistoryStoreTests.SeedPlayer(env.Db, joined, T, 7, aid: Aid, tag: "NAM", gid: 22, name: "Newbie"); // no baseline

        // History tab: who joined or left on which stored roster day.
        var (status, html) = await env.GetAsync("/alliances/1241/NAM?tab=history");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Matches(new Regex("data-joined[^>]*>.*Newbie", RegexOptions.Singleline), html);
        Assert.Matches(new Regex("data-left[^>]*>.*Gone", RegexOptions.Singleline), html);

        // Growth tab: gainers and stallers for each window, and the possibly inactive members the old history fold listed.
        var (growthStatus, growth) = await env.GetAsync("/alliances/1241/NAM?tab=growth");

        Assert.Equal(HttpStatusCode.OK, growthStatus);
        foreach (var window in new[] { "7", "30" })
        {
            var gainers = Regex.Match(growth, $"data-gainers=\"{window}\".*?</ol>", RegexOptions.Singleline).Value;
            Assert.Contains("KungfuQwerty", gainers);
            Assert.DoesNotContain("Newbie", gainers);
            var stallers = Regex.Match(growth, $"data-stallers=\"{window}\".*?</ol>", RegexOptions.Singleline).Value;
            Assert.Contains("Sleepy", stallers);
            Assert.DoesNotContain("Newbie", stallers);
        }

        Assert.Matches("data-inactive[^>]*>.*Sleepy", Regex.Replace(growth, "\\s+", " "));
    }

    [Fact]
    public async Task Alliance_page_says_renamed_from_old_tag()
    {
        await HistoryStoreTests.SeedAlliance(env.Db, Aid, T.AddDays(-5), "OLDT", 1);
        await HistoryStoreTests.SeedAlliance(env.Db, Aid, T.AddDays(-1), "NAM", 2);

        var html = (await env.GetAsync("/alliances/1241/NAM?tab=history")).Html;

        Assert.Contains("data-renamed-from=\"OLDT\"", html);
    }

    [Fact]
    public async Task Kingdom_page_shows_trend()
    {
        for (var i = 8; i >= 0; i--)
            await env.Db.ExecuteAsync(
                "INSERT INTO kingdom_snapshots (kid, day, power, player_count, data_utc) VALUES (1241, @d, @p, 2000, @d)",
                new { d = T.AddDays(-i).ToDateTime(TimeOnly.MinValue), p = 100_000_000_000L + (8 - i) * 1_000_000_000L }
            );

        var section = Section((await env.GetAsync("/kingdoms/1241?open=history")).Html, "kingdom");

        Assert.Contains("<svg", section);
        Assert.Contains("value=\"7000000000\"", section);
    }

    [Fact]
    public async Task Kingdom_history_is_not_loaded_until_asked()
    {
        for (var i = 8; i >= 0; i--)
            await env.Db.ExecuteAsync(
                "INSERT INTO kingdom_snapshots (kid, day, power, player_count, data_utc) VALUES (1241, @d, @p, 2000, @d)",
                new { d = T.AddDays(-i).ToDateTime(TimeOnly.MinValue), p = 100_000_000_000L + (8 - i) * 1_000_000_000L }
            );

        var closed = (await env.GetAsync("/kingdoms/1241")).Html;

        var fold = Regex.Match(closed, "<details[^>]*id=\"history\"[^>]*>").Value;
        Assert.NotEmpty(fold);
        Assert.DoesNotMatch("\\sopen[\\s>=]", fold);
        Assert.DoesNotContain("data-history=\"kingdom\"", closed);
        Assert.Contains("href=\"/kingdoms/1241?open=history#history\"", closed);

        var opened = (await env.GetAsync("/kingdoms/1241?open=history")).Html;

        Assert.Matches("<details[^>]*id=\"history\"[^>]*\\sopen[\\s>=]", opened);
        Assert.Contains("data-history=\"kingdom\"", opened);
    }

    [Fact]
    public async Task History_feature_can_be_switched_off()
    {
        await SeedPlayerDays(8, 1_000_000_000, 1_000_000);
        await env.Get<FeatureAccessStore>().SaveAsync(HistoryFeatures.View, Audiences.Off);

        var (status, html) = await env.GetAsync("/players/183828662?open=history");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-history=", html);
    }

    [Fact]
    public async Task History_sections_render_in_arabic()
    {
        await SeedPlayerDays(8, 1_000_000_000, 1_000_000);

        var html = (await env.GetAsync("/players/183828662", "ar")).Html;
        var section = PlayerSection(html);

        Assert.Contains("السجل", html); // the fold's title; the section itself no longer repeats it
        Assert.DoesNotContain("Power over", section);
        Assert.DoesNotContain("7 days", section);
    }
}
