using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Controllers;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Events.Controllers;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

public class LineupTests
{
    private static List<LineupCandidate> Players(params long?[] powers) =>
        powers.Select((p, i) => new LineupCandidate((100000 + i).ToString(), p)).ToList();

    [Fact]
    public void Captains_are_the_strongest()
    {
        var slots = LineupBuilder.Suggest(Players(10, 90, 50, 80, 20), teams: 2, rows: 2, rowSize: 2);
        var captains = slots.Where(s => s.Captain).OrderBy(s => s.Team).ToList();
        Assert.Equal(["100001", "100003"], captains.Select(c => c.GovernorId)); // 90 and 80
        Assert.All(captains, c => Assert.Equal(LineupBuilder.ReasonCaptain, c.Reason));
    }

    [Fact]
    public void Team_totals_are_balanced()
    {
        var powers = new long?[] { 100, 95, 90, 85, 80, 75, 70, 65, 60, 55, 50, 45, 40, 35 };
        var slots = LineupBuilder.Suggest(Players(powers), teams: 2, rows: 3, rowSize: 2);
        var power = Players(powers).ToDictionary(p => p.GovernorId, p => p.Power!.Value);
        var totals = slots.Where(s => s.Team > 0).GroupBy(s => s.Team).Select(g => g.Sum(s => power[s.GovernorId])).ToList();

        Assert.Equal(2, totals.Count);
        Assert.True(Math.Abs(totals[0] - totals[1]) <= 35, $"{totals[0]} vs {totals[1]}");
        // Each row holds at most rowSize players.
        Assert.All(slots.Where(s => s.Team > 0 && !s.Captain).GroupBy(s => (s.Team, s.Row)), g => Assert.True(g.Count() <= 2));
    }

    [Fact]
    public void Overflow_goes_to_bench_and_unknown_power_goes_last()
    {
        var slots = LineupBuilder.Suggest(Players(null, 10, 20, 30, 40), teams: 1, rows: 1, rowSize: 2);
        Assert.Equal("100004", slots.Single(s => s.Captain).GovernorId);
        var bench = slots.Where(s => s.Team == 0).Select(s => s.GovernorId).ToList();
        Assert.Equal(["100001", "100000"], bench); // 10, then unknown
        Assert.All(slots.Where(s => s.Team == 0), s => Assert.Equal(LineupBuilder.ReasonBench, s.Reason));
    }

    [Fact]
    public void Place_values_parse()
    {
        Assert.True(AdminEventsController.TryParsePlace("captain-2", out var t, out var r, out var c));
        Assert.Equal((2, 0, true), (t, r, c));
        Assert.True(AdminEventsController.TryParsePlace("1-3", out t, out r, out c));
        Assert.Equal((1, 3, false), (t, r, c));
        Assert.True(AdminEventsController.TryParsePlace("bench", out t, out _, out _));
        Assert.Equal(0, t);
        Assert.False(AdminEventsController.TryParsePlace("0-1", out _, out _, out _));
        Assert.False(AdminEventsController.TryParsePlace("x", out _, out _, out _));
    }

    [Fact]
    public async Task Owner_suggests_adjusts_and_publishes()
    {
        using var env = new EventsEnv();
        var ids = new[] { "111111", "222222", "333333", "444444" };
        for (var i = 0; i < ids.Length; i++)
            env.KnowPlayer(ids[i], name: "P" + i, power: (i + 1) * 1_000_000);
        var ev = await env.EventAsync(); // Swordland: 2 teams × 4 rows × 5
        var type = await env.TypeAsync();
        foreach (var id in ids)
            await env.Signups.SubmitAsync(ev, type, new SignupInput(id, null, null, null, null, null), null);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/events/{ev.Id}";
        var s = new UserSession(env.Site);

        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync($"/sign-ups/{ev.Code}/lineup")).StatusCode);

        var suggest = await owner.PostFormAsync(url, url + "/lineup/suggest", new());
        Assert.Contains("done=lineup-suggested", suggest.Headers.Location!.OriginalString);
        var page = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains("data-lineup-member=\"444444\" data-lineup-place=\"captain-1\"", page);
        Assert.Contains("data-lineup-member=\"333333\" data-lineup-place=\"captain-2\"", page);

        var move = await owner.PostFormAsync(url, url + "/lineup/move", new() { ["governorId"] = "111111", ["place"] = "captain-1" });
        Assert.Contains("done=lineup-moved", move.Headers.Location!.OriginalString);
        var slots = await env.Get<LineupService>().GetAsync(ev.Id);
        Assert.True(slots.Single(x => x.GovernorId == "111111").Captain);
        Assert.Equal((1, 1, false), slots.Where(x => x.GovernorId == "444444").Select(x => (x.Team, x.Row, x.Captain)).Single());

        var badMove = await owner.PostFormAsync(url, url + "/lineup/move", new() { ["governorId"] = "111111", ["place"] = "9-1" });
        Assert.Contains("error=lineup-move", badMove.Headers.Location!.OriginalString);

        var publish = await owner.PostFormAsync(url, url + "/lineup/publish", new());
        Assert.Contains("done=lineup-published", publish.Headers.Location!.OriginalString);
        Assert.Single(env.Raised.All.OfType<LineupPublished>(), e => e.EventId == ev.Id);

        var lineup = await s.GetAsync($"/sign-ups/{ev.Code}/lineup");
        Assert.Equal(HttpStatusCode.OK, lineup.StatusCode);
        var html = await lineup.Content.ReadAsStringAsync();
        Assert.Contains("data-lineup-team=\"2\"", html);
        Assert.Contains("data-lineup-member=\"111111\"", html);
        Assert.Contains("data-signup-lineup-link", await (await s.GetAsync("/sign-ups/" + ev.Code)).Content.ReadAsStringAsync());
        Assert.Equal("image/svg+xml", (await s.GetAsync($"/sign-ups/{ev.Code}/lineup/qr.svg")).Content.Headers.ContentType!.MediaType);

        foreach (var signup in await env.Signups.ListAsync(ev.Id))
            await env.Signups.RemoveAsync(signup.Id);
        var empty = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains($"action=\"{url}/lineup/unpublish\"", empty);
        await owner.PostFormAsync(url, url + "/lineup/unpublish", new());
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync($"/sign-ups/{ev.Code}/lineup")).StatusCode);
    }

    [Fact]
    public async Task Full_rows_reject_moves_and_send_a_displaced_captain_to_the_bench()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync();
        var type = (await env.TypeAsync()) with { Teams = 1, RowsPerTeam = 1, RowSize = 1 };
        var ids = new[] { "111111", "222222", "333333" };
        foreach (var id in ids)
        {
            env.KnowPlayer(id);
            await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(id, null, null, null, null, null));
        }

        var lineups = env.Get<LineupService>();
        Assert.True(await lineups.MoveAsync(ev, type, ids[0], 1, 0, true));
        Assert.True(await lineups.MoveAsync(ev, type, ids[1], 1, 1, false));
        Assert.False(await lineups.MoveAsync(ev, type, ids[2], 1, 1, false));
        Assert.True(await lineups.MoveAsync(ev, type, ids[2], 1, 0, true));

        var slots = await lineups.GetAsync(ev.Id);
        Assert.Equal(ids[2], slots.Single(s => s.Captain).GovernorId);
        Assert.Equal(ids[1], slots.Single(s => s.Team == 1 && s.Row == 1).GovernorId);
        Assert.Equal(ids[0], slots.Single(s => s.Team == 0).GovernorId);
    }

    /// <summary>The governor IDs listed in the bench fold of a published lineup page.</summary>
    private static List<string> BenchIds(string html)
    {
        var fold = Regex.Match(html, "<details[^>]*data-lineup-bench[^>]*>.*?</details>", RegexOptions.Singleline).Value;
        return Regex.Matches(fold, "data-lineup-member=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
    }

    [Fact]
    public async Task Public_lineup_pages_the_bench()
    {
        using var env = new EventsEnv();
        await env.Configure(s => s with { ListPageSize = 3 });
        var typeId = await env.Types.AddAsync(
            new EventType(
                0,
                "bench-teams",
                new Dictionary<string, string> { ["en"] = "Bench teams" },
                new Dictionary<string, string>(),
                true,
                97,
                HasTeams: true,
                Teams: 2,
                RowsPerTeam: 2,
                RowSize: 2,
                MaxSignups: 0,
                DeadlineMinutes: 0,
                DurationMinutes: 60,
                AskAvailability: false,
                AskTroopType: false,
                AskTroopTier: false,
                TroopTierMax: 0,
                AskTruegold: false,
                TruegoldMax: 0,
                AskNote: false,
                Repeat: null
            )
        );
        var type = (await env.Types.GetAsync(typeId!.Value))!;
        var ev = (await env.Events.CreateAsync(type, env.Now.AddHours(48), null, false))!;
        for (var i = 0; i < 14; i++)
        {
            var id = (100000 + i).ToString();
            env.KnowPlayer(id, name: "P" + i, power: (i + 1) * 1_000_000);
            await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(id, null, null, null, null, null));
        }
        var lineup = env.Get<LineupService>();
        Assert.True(await lineup.SuggestAsync(ev, type));
        await lineup.SetPublishedAsync(ev, true);

        var s = new UserSession(env.Site);
        var page1 = await (await s.GetAsync($"/sign-ups/{ev.Code}/lineup")).Content.ReadAsStringAsync();
        Assert.Contains("data-lineup-team=\"1\"", page1);
        var bench1 = BenchIds(page1);
        Assert.Equal(3, bench1.Count);
        Assert.Contains("bench=2", page1);

        var page2 = await (await s.GetAsync($"/sign-ups/{ev.Code}/lineup?bench=2")).Content.ReadAsStringAsync();
        var bench2 = BenchIds(page2);
        Assert.Single(bench2);
        Assert.Empty(bench1.Intersect(bench2));
        Assert.Equal(4, bench1.Concat(bench2).Distinct().Count());
    }

    [Fact]
    public async Task Lineup_tools_only_for_team_events()
    {
        using var env = new EventsEnv();
        var ev = await env.EventAsync("bear-hunt");
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/events/{ev.Id}";
        Assert.DoesNotContain("data-admin-lineup", await (await owner.GetAsync(url)).Content.ReadAsStringAsync());
        var res = await owner.PostFormAsync(url, url + "/lineup/suggest", new());
        Assert.Contains("error=lineup-no-teams", res.Headers.Location!.OriginalString);
    }
}
