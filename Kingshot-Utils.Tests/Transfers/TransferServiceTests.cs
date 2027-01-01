using System.Globalization;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Feeds;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Transfers;

/// <summary>What a transfers page is given, and when opening it asks the source (needs MySQL).</summary>
public sealed class TransferServiceTests : IDisposable
{
    private const string Month = "2026-11";
    private const string Older = "2026-09";
    private const int Kid = 1501;
    private static readonly DateTime Now = FeedTestSite.T0.UtcDateTime;

    private readonly FeedTestSite _e = new();
    private readonly TransferStore _store;

    public TransferServiceTests()
    {
        _store = _e.Get<TransferStore>();
        _e.Fake.KingdomTransfers.Returns(Answer());
    }

    public void Dispose() => _e.Dispose();

    /// <summary>One strong arrival from 1505 and one departure to 1600.</summary>
    private static KingdomTransfersDto Answer() =>
        new()
        {
            Ok = true,
            In = [Player(11, 1505, Kid, 512)],
            Out = [Player(12, Kid, 1600, 100)],
        };

    private static TransferMoveDto Player(long uid, int from, int to, long power) =>
        new()
        {
            Uid = uid,
            GovernorId = uid + 1000,
            NickName = "Player " + uid.ToString(CultureInfo.InvariantCulture),
            AllianceAbbr = "PHX",
            Power = power,
            TownCenterLevel = 30,
            FromKingdom = from,
            ToKingdom = to,
        };

    private static TransferWindow Window(string month, DateTime? starts, DateTime? ends, params TransferGroupRow[] groups) =>
        new(month, month, starts, ends, false, groups);

    private async Task SeedAsync(params TransferWindow[] windows)
    {
        await _e.TransfersOnAsync();
        await _store.SaveIndexAsync(windows, _e.Clock.GetUtcNow().UtcDateTime, default);
    }

    /// <summary>A transfer running for another three days, without groups.</summary>
    private Task SeedLiveAsync() => SeedAsync(Window(Month, Now.AddDays(-1), Now.AddDays(3)));

    private Task<KingdomTransfersVm?> Kingdom(string? month = Month, int kid = Kid, bool wait = true) =>
        _e.InRequestAsync((services, _) => services.GetRequiredService<TransferService>().KingdomAsync(kid, month, wait, default));

    private Task<TransferRankingVm?> Ranking(string? month = Month, int? group = null) =>
        _e.InRequestAsync((services, _) => services.GetRequiredService<TransferService>().RankingAsync(month, group, default));

    private void Later(TimeSpan by) => _e.Clock.Advance(by);

    private int Calls => _e.Fake.KingdomTransfers.Calls;

    [Fact]
    public async Task Off_is_null_and_makes_no_call()
    {
        await _store.SaveIndexAsync([Window(Month, Now.AddDays(-1), Now.AddDays(3))], Now, default);

        Assert.Null(await Kingdom());
        Assert.Null(await Ranking());
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task A_month_nobody_listed_is_null()
    {
        await SeedLiveAsync();

        Assert.Null(await Kingdom("2026-01"));
        Assert.Null(await Ranking("2026-01"));
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task The_default_month_is_the_newest_that_has_started()
    {
        await SeedAsync(
            Window("2027-01", Now.AddDays(30), Now.AddDays(35)),
            Window(Month, Now.AddDays(-1), Now.AddDays(3)),
            Window(Older, Now.AddDays(-60), Now.AddDays(-56))
        );

        var vm = await Kingdom(null);

        Assert.Equal(Month, vm!.Window.Month);
        Assert.Equal([Month, Older], vm.Months.Select(w => w.Month)); // 2027-01 has not started
        Assert.Null(await Kingdom("2027-01"));
        Assert.Null(await Ranking("2027-01"));
        Assert.Equal(Month, (await Ranking(null))!.Window.Month);
    }

    [Fact]
    public async Task A_transfer_that_has_not_started_is_not_loaded()
    {
        await SeedAsync(Window(Month, Now.AddDays(1), Now.AddDays(3)));

        Assert.Null(await Kingdom());
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task A_kingdom_in_a_stored_group_makes_no_call()
    {
        var group = new TransferGroupRow(6, 1427, 1689, null);
        await SeedAsync(Window(Month, Now.AddDays(-1), Now.AddDays(3), group));
        await _store.SaveGroupAsync(Month, group, TransferRows.From([Player(11, 1505, Kid, 512)]), null, Now, default);
        Later(TimeSpan.FromHours(5)); // the job reads it, however old the copy is

        var vm = await Kingdom();

        Assert.Null(vm!.Load);
        Assert.Equal(1505, Assert.Single(vm.In).OtherKid);
        Assert.Equal(Now, vm.ReadUtc);
        Assert.False(vm.Final);
        Assert.Equal(0, Calls); // the page's own call: the job, a hosted service, wakes when the clock moves
    }

    [Fact]
    public async Task A_kingdom_in_a_group_the_job_does_not_read_is_loaded()
    {
        await SeedAsync(Window(Month, Now.AddDays(-1), Now.AddDays(3), new TransferGroupRow(6, 1427, 1689, null)));
        await _e.SetAsync(TransferSettings.Groups.Key, "\"home\"");
        await _e.SetSiteAsync(s => s with { HomeKingdomId = 100 });

        var vm = await Kingdom();

        Assert.Equal(FeedLoadState.Loaded, vm!.Load!.State);
        Assert.Equal(1, Calls);
    }

    [Fact]
    public async Task A_month_without_groups_is_loaded_once()
    {
        await SeedAsync(Window(Older, Now.AddDays(-60), Now.AddDays(-56)));

        var vm = await Kingdom(Older);
        Later(TimeSpan.FromDays(2));
        var again = await Kingdom(Older);

        Assert.Equal(1, Calls);
        Assert.Equal((Kid, Older), Assert.Single(_e.Fake.KingdomTransfersRequests));
        Assert.Equal(FeedLoadState.Loaded, vm!.Load!.State);
        var arrival = Assert.Single(vm.In);
        Assert.Equal(("1011", "Player 11", "PHX", 512L, 30, 1505), (arrival.GovernorId, arrival.Name, arrival.Tag, arrival.Power, arrival.TownCenter, arrival.OtherKid));
        Assert.Equal(1600, Assert.Single(vm.Out).OtherKid);
        Assert.Equal((0, 412L), (vm.NetPlayers, vm.NetPower));
        Assert.Equal(Now, vm.ReadUtc);
        Assert.True(vm.Final);
        Assert.Equal(TransferLoadOutcome.Ok, vm.Outcome);
        Assert.Null(again!.Load);
        Assert.Single(again.In);
    }

    [Fact]
    public async Task Not_found_is_remembered_and_final_after_the_settle_days()
    {
        await SeedAsync(Window(Month, Now.AddDays(-4), Now.AddDays(-1)));
        _e.Fake.KingdomTransfers.Returns(MightPulseStatus.NotFound);

        var first = await Kingdom();
        var soon = await Kingdom();

        Assert.Equal(1, Calls);
        Assert.Equal((TransferLoadOutcome.NotFound, false), (first!.Outcome, first.Final));
        Assert.Null(first.ReadUtc);
        Assert.Null(soon!.Load);

        Later(TimeSpan.FromDays(3)); // past the end plus the 3 settle days: one more look
        var settled = await Kingdom();
        Later(TimeSpan.FromDays(30));
        var later = await Kingdom();

        Assert.Equal(2, Calls);
        Assert.True(settled!.Final);
        Assert.True(later!.Final);
        Assert.Null(later.Load);
    }

    [Fact]
    public async Task A_failure_is_tried_again_after_ten_minutes()
    {
        await SeedLiveAsync();
        _e.Fake.KingdomTransfers.Returns(MightPulseStatus.Unavailable);

        var first = await Kingdom();
        Assert.Equal((FeedLoadState.Failed, TransferLoadOutcome.Failed), (first!.Load!.State, first.Outcome));
        Later(TimeSpan.FromMinutes(9));
        var waiting = await Kingdom();
        Assert.Equal((TransferLoadOutcome.Failed, 1), (waiting!.Outcome, Calls));
        Assert.Null(waiting.Load);
        Assert.Null(waiting.ReadUtc); // never the time of a failure

        Later(TimeSpan.FromMinutes(1));
        await Kingdom();

        Assert.Equal(2, Calls);
    }

    [Fact]
    public async Task A_read_that_throws_waits_like_any_failure()
    {
        await SeedLiveAsync();
        _e.Fake.KingdomTransfers.Throws = new InvalidOperationException("boom");

        await Kingdom();
        var next = await Kingdom();

        Assert.Equal(1, Calls);
        Assert.Equal(TransferLoadOutcome.Failed, next!.Outcome);
    }

    [Fact]
    public async Task A_refusal_that_is_soon_over_stores_nothing()
    {
        await SeedLiveAsync();
        _e.Fake.KingdomTransfers.Result = new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(10));

        Assert.Equal(FeedLoadState.Failed, (await Kingdom())!.Load!.State);

        var coverage = await _store.CoverageAsync(Month, Kid, default);
        Assert.Null(coverage.TriedUtc);
        Assert.Null(coverage.Outcome);
    }

    [Fact]
    public async Task An_old_copy_is_shown_while_the_new_one_loads()
    {
        await SeedLiveAsync();
        await Kingdom();
        Later(TimeSpan.FromMinutes(59));
        Assert.Null((await Kingdom())!.Load); // still fresh enough
        Later(TimeSpan.FromMinutes(1));
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var vm = await Kingdom(wait: false);

        Assert.Equal(FeedLoadState.Loading, vm!.Load!.State);
        Assert.Equal($"kingdomtransfers:{Kid}:{Month}", vm.Load.FetchingKey);
        Assert.Single(vm.In);
        Assert.Equal(Now, vm.ReadUtc);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        Assert.Equal(2, Calls);
    }

    [Fact]
    public async Task With_page_loading_off_only_the_stored_copy_is_shown()
    {
        await SeedLiveAsync();
        await _e.SetAsync(TransferSettings.PageLoad.Key, "false");

        var vm = await Kingdom();

        Assert.Equal((FeedLoadState.Refused, "off"), (vm!.Load!.State, vm.Load.Reason));
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task A_removed_player_is_not_listed()
    {
        await SeedLiveAsync();
        var removals = _e.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync("1011", null, "please", null)).RequestId, null));

        var vm = await Kingdom();

        Assert.Empty(vm!.In);
        Assert.Single(vm.Out);
        Assert.Equal((-1, -100L), (vm.NetPlayers, vm.NetPower));
        Assert.DoesNotContain(await _store.MovesOfAsync(Month, Kid, default), m => m.GovernorId == 1011);
    }

    [Fact]
    public async Task A_player_removed_after_the_save_is_filtered_when_read()
    {
        await SeedLiveAsync();
        await Kingdom();
        var removals = _e.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync("1011", null, "please", null)).RequestId, null));
        // Put the row back, as a save that raced the removal would.
        await _store.SaveKingdomAsync(Month, Kid, TransferRows.From([Player(11, 1505, Kid, 512)]), null, Now, default);

        Assert.Empty((await Kingdom())!.In);
    }

    [Fact]
    public async Task An_answer_without_its_lists_is_a_failure_that_keeps_the_stored_moves()
    {
        await SeedLiveAsync();
        await Kingdom();
        Later(TimeSpan.FromHours(2));
        _e.Fake.KingdomTransfers.Returns(new KingdomTransfersDto { Ok = true, Totals = new TransferTotalsDto { In = 1, Out = 1 } });

        var vm = await Kingdom();

        Assert.Equal((FeedLoadState.Failed, TransferLoadOutcome.Failed), (vm!.Load!.State, vm.Outcome));
        Assert.Single(vm.In);
        Assert.Single(vm.Out);
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        var key = new KingdomTransfersResource(Kid, Month).Key;
        Assert.Equal(FetchState.Unavailable, await _e.Get<ResilientMightPulseClient>().StateOfAsync(key, default));
    }

    [Fact]
    public async Task The_ranking_comes_from_stored_data_only()
    {
        var six = new TransferGroupRow(6, 1427, 1689, null);
        var seven = new TransferGroupRow(7, 1690, 1800, null);
        await SeedAsync(Window(Month, Now.AddDays(-10), Now.AddDays(-7), six, seven));
        await _store.SaveGroupAsync(Month, six, TransferRows.From([Player(11, 1505, Kid, 512)]), null, Now, default);

        var part = await Ranking();
        var one = await Ranking(group: 6);
        await _store.SaveGroupAsync(Month, seven, TransferRows.From([Player(13, 1700, 1701, 7)]), null, Now.AddHours(1), default);
        var all = await Ranking();

        Assert.Equal(0, _e.Fake.TotalCalls);
        // Final speaks of the groups that were read; that group 7 was not is said by the counts.
        Assert.Equal((true, 1, 2), (part!.Final, part.GroupsRead, part.GroupsShown));
        Assert.Equal((true, 1, 1), (one!.Final, one.GroupsRead, one.GroupsShown));
        Assert.Equal(6, one.Group);
        Assert.Equal([Kid, 1505], one.Rows.Select(r => r.Kid));
        Assert.Equal((true, 2, 2), (all!.Final, all.GroupsRead, all.GroupsShown));
        Assert.Equal(Now, all.OldestReadUtc);
        Assert.Equal([Kid, 1701, 1700, 1505], all.Rows.Select(r => r.Kid));
    }
}
