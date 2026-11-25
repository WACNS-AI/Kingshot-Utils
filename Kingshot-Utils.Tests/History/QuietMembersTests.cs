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
                QuietMembersDays = new SiteSettings().QuietMembersDays, // other tests here change these; start each from the default
                QuietMembersAnyAlliance = true,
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

    /// <summary>NAM with its home role taken away: neither the home alliance nor watched, only crawled.</summary>
    private async Task NotHomeAsync(bool anyAlliance)
    {
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeAllianceTag = null, QuietMembersAnyAlliance = anyAlliance });
    }

    [Fact]
    public async Task Any_alliance_with_history_gets_the_list_and_a_link_from_its_page()
    {
        await SeedAsync();
        await NotHomeAsync(anyAlliance: true);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var html = await (await owner.GetAsync("/history/quiet?a=1241/NAM")).Content.ReadAsStringAsync();
        Assert.Contains("Still", Group(html, "quiet"));
        Assert.Contains("Busy", Group(html, "signals"));

        var page = await (await owner.GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync();
        Assert.Equal(1, Regex.Count(page, "data-quiet-link")); // once, even for a manager who could watch it
        Assert.Contains("href=\"/history/quiet?a=1241%2FNAM\"", page);
    }

    [Fact]
    public async Task Switched_off_only_home_and_watched_alliances_get_the_list()
    {
        await SeedAsync();
        await NotHomeAsync(anyAlliance: false);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var html = await (await owner.GetAsync("/history/quiet?a=1241/NAM")).Content.ReadAsStringAsync();
        Assert.Contains("data-quiet-none", html);
        Assert.DoesNotContain("data-quiet-link", await (await owner.GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_bad_alliance_key_falls_back_to_the_picker()
    {
        await SeedAsync();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var html = await (await owner.GetAsync("/history/quiet?a=not-an-alliance")).Content.ReadAsStringAsync();
        Assert.Contains("Still", Group(html, "quiet")); // the home alliance, as without ?a=
    }

    [Fact]
    public async Task The_view_carries_the_latest_roster_day()
    {
        await SeedAsync();
        await HistoryStoreTests.SeedRoster(env.Db, Aid, T.AddDays(-1), true, 1, 2);

        var vm = await env.Get<HistoryService>().QuietMembersAsync("1241/NAM", CancellationToken.None);

        Assert.Equal(T, vm.LatestDay);
    }

    [Fact]
    public async Task Without_rosters_the_latest_roster_day_is_null()
    {
        await SeedAsync();
        await env.Db.ExecuteAsync("DELETE FROM alliance_roster_days");

        var vm = await env.Get<HistoryService>().QuietMembersAsync("1241/NAM", CancellationToken.None);

        Assert.Null(vm.LatestDay);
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
