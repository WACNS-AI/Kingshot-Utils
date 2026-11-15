using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Events;
using Kingshot_Utils.History;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.History;

public class QuietMembersTests(HistorySite env) : IClassFixture<HistorySite>, IAsyncLifetime
{
    private const long Aid = 125000066;
    private static DateOnly T => HistorySite.Today;

    public async Task InitializeAsync()
    {
        await env.ResetAsync();
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "NAM",
                EventReliabilityMinEvents = 1,
            }
        );
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string Group(string html, string status) =>
        Regex.Match(html, $"data-quiet-group=\"{status}\".*?</section>", RegexOptions.Singleline).Value;

    private async Task SeedAsync()
    {
        await HistoryStoreTests.SeedAlliance(env.Db, Aid, T, "NAM", 1);
        await HistoryStoreTests.SeedRoster(env.Db, Aid, T, true, 1, 2, 3);
        for (var i = 8; i >= 0; i--)
        {
            var day = T.AddDays(-i);
            await HistoryStoreTests.SeedPlayer(env.Db, 1, day, 1000 + (i == 0 ? 5 : 0), aid: Aid, tag: "NAM", gid: 101, name: "Busy");
            await HistoryStoreTests.SeedPlayer(env.Db, 2, day, 2000, aid: Aid, tag: "NAM", gid: 102, name: "Still");
        }

        await HistoryStoreTests.SeedPlayer(env.Db, 3, T.AddDays(-1), 3000, aid: Aid, tag: "NAM", gid: 103, name: "Fresh");
        await HistoryStoreTests.SeedPlayer(env.Db, 3, T, 3000, aid: Aid, tag: "NAM", gid: 103, name: "Fresh");
    }

    [Fact]
    public async Task Owner_sees_signals_quiet_and_not_enough_data()
    {
        await SeedAsync();
        var type = (await env.Get<EventTypeStore>().FindBySlugAsync("swordland-showdown"))!;
        var ev = (await env.Get<EventStore>().CreateAsync(type, DateTime.UtcNow.AddDays(-2), null, false))!;
        await env.Db.ExecuteAsync(
            "INSERT INTO event_signups (event_id, governor_id, source, attendance, created_utc, updated_utc) "
                + "VALUES (@id, '102', 'owner', 'no_show', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))",
            new { id = ev.Id }
        );

        var owner = await AdminSession.SignedInAsync(env.Site);
        var res = await owner.GetAsync("/history/quiet");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("signals, not login times", html);
        Assert.Contains("Busy", Group(html, "signals"));
        var quiet = Group(html, "quiet");
        Assert.Contains("Still", quiet);
        Assert.Contains("Joined 0 of 1", quiet);
        Assert.Contains("Fresh", Group(html, "nodata"));
        Assert.DoesNotContain("Busy", quiet);
    }

    [Fact]
    public async Task The_window_is_an_owner_setting()
    {
        await SeedAsync();
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { QuietMembersDays = 30 });

        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/history/quiet")).Content.ReadAsStringAsync();

        Assert.Contains("Still", Group(html, "nodata")); // only 8 days of snapshots, 30 needed
    }

    [Fact]
    public async Task Visitors_do_not_see_the_list_by_default()
    {
        await SeedAsync();

        var (status, html) = await env.GetAsync("/history/quiet");

        _ = status;
        Assert.DoesNotContain("data-quiet-group", html);
        Assert.DoesNotContain("Still", html);
    }
}
