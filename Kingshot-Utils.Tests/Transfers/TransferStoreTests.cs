using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Transfers;

/// <summary>The four transfer tables, the store and the opt-out delete. Needs MySQL.</summary>
public class TransferStoreTests : IClassFixture<SiteFactory>
{
    private const string Month = "2026-11";
    private static readonly DateTime T0 = new(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc);
    private static readonly TransferGroupRow G1 = new(1, 1, 200, null);
    private static readonly TransferGroupRow G6 = new(6, 1427, 1689, null);

    private readonly SiteFactory _f;
    private readonly IMySqlDb _db;
    private readonly TransferStore _store;

    public TransferStoreTests(SiteFactory f)
    {
        _f = f;
        _db = f.Services.GetRequiredService<IMySqlDb>();
        _store = f.Services.GetRequiredService<TransferStore>();
        foreach (var t in new[] { "transfer_windows", "transfer_groups", "transfer_moves", "transfer_loads", "player_removals", "player_removal_requests" })
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
    }

    private static TransferMove Move(long uid, int from, int to, long? power = 100, string? tag = "TAG", string? name = "Player", DateTime? seen = null) =>
        new(uid, uid + 1000, name, tag, power, 30, from, to, seen);

    private static TransferWindow Window(string month, params TransferGroupRow[] groups) => new(month, "Transfer " + month, T0, T0.AddDays(3), true, groups);

    private Task<int> Save(TransferGroupRow group, IReadOnlyList<TransferMove> moves, DateTime? now = null, DateTime? sourceUpdated = null, string month = Month) =>
        _store.SaveGroupAsync(month, group, moves, sourceUpdated, now ?? T0, CancellationToken.None);

    private async Task<List<long>> Uids(string month = Month) =>
        (await _db.QueryAsync<long>("SELECT uid FROM transfer_moves WHERE month = @month ORDER BY uid", new { month })).ToList();

    private Task<TransferCoverage> Coverage(int kid) => _store.CoverageAsync(Month, kid, CancellationToken.None);

    [Fact]
    public async Task The_index_keeps_what_was_read_until_the_range_changes()
    {
        await _store.SaveIndexAsync([Window("2026-09"), Window(Month, G6, G1)], T0, CancellationToken.None);
        await Save(G1, [Move(1, 100, 101)]);
        await Save(G6, [Move(2, 1605, 1601)]);

        // Group 1 has another range now, group 6 is unchanged, group 7 is new.
        var moved = new TransferGroupRow(1, 1, 250, null);
        await _store.SaveIndexAsync([Window(Month, moved, G6, new TransferGroupRow(7, 1690, 1800, null))], T0.AddHours(1), CancellationToken.None);

        var windows = await _store.WindowsAsync(CancellationToken.None);
        Assert.Equal([Month, "2026-09"], windows.Select(w => w.Month));
        Assert.Equal(("Transfer 2026-11", T0, T0.AddDays(3), true), (windows[0].Name, windows[0].StartsUtc, windows[0].EndsUtc, windows[0].Live));
        Assert.Equal([moved, G6 with { ReadUtc = T0 }, new TransferGroupRow(7, 1690, 1800, null)], windows[0].Groups);

        // A month listed without groups keeps the ones it has; a group no longer listed goes.
        await _store.SaveIndexAsync([Window(Month)], T0.AddHours(2), CancellationToken.None);
        Assert.Equal(3, (await _store.WindowsAsync(CancellationToken.None))[0].Groups.Count);
        await _store.SaveIndexAsync([Window(Month, G6)], T0.AddHours(3), CancellationToken.None);
        Assert.Equal([6], (await _store.WindowsAsync(CancellationToken.None))[0].Groups.Select(g => g.Group));
    }

    [Fact]
    public async Task A_group_answer_replaces_the_moves_of_its_kingdoms()
    {
        var a = Move(1, 1605, 1601);
        Assert.Equal(2, await Save(G6, [a, Move(2, 1500, 1427)]));
        await Save(G1, [Move(3, 100, 101)]);
        await Save(G6, [Move(4, 1605, 1601)], month: "2026-09");

        Assert.Equal(1, await Save(G6, [a]));

        Assert.Equal([1L, 3L], await Uids());
        Assert.Equal([4L], await Uids("2026-09"));
    }

    [Fact]
    public async Task Saving_the_same_answer_twice_writes_nothing()
    {
        // Sub-microsecond time, a too long name and tag, and nulls must all compare equal to what was stored.
        var seen = T0.AddTicks(7);
        TransferMove[] moves =
        [
            Move(1, 1605, 1601, seen: seen, name: new string('n', 99) + "\U0001F600\U0001F600", tag: new string('t', 30)),
            Move(2, 1500, 1427, power: null, tag: null, name: null),
        ];
        Assert.Equal(2, await Save(G6, moves, sourceUpdated: T0));
        Assert.Equal(0, await Save(G6, moves, now: T0.AddHours(1), sourceUpdated: T0.AddMinutes(30)));
        Assert.Equal(T0.AddHours(1), (await Coverage(1601)).ReadUtc);

        var stored = (await _store.MovesOfAsync(Month, 1601, CancellationToken.None)).Single();
        Assert.Equal(new string('n', 99) + "\U0001F600", stored.Name);
        Assert.Equal(new string('t', 20), stored.Tag);
        Assert.Equal(T0, stored.SeenUtc);
    }

    [Fact]
    public async Task Only_the_changed_row_is_written()
    {
        TransferMove[] moves = [Move(1, 1605, 1601), Move(2, 1500, 1427), Move(3, 1430, 1440)];
        await Save(G6, moves);
        Assert.Equal(1, await Save(G6, [moves[0], moves[1] with { Tag = "NEW" }, moves[2]]));
        Assert.Equal("NEW", (await _store.MovesOfAsync(Month, 1500, CancellationToken.None)).Single().Tag);
        Assert.Equal(1, await Save(G6, [moves[0] with { Power = 101 }, moves[1] with { Tag = "NEW" }, moves[2]]));
        Assert.Equal(1, await Save(G6, [moves[0] with { Power = 101, SeenUtc = T0 }, moves[1] with { Tag = "NEW" }, moves[2]]));
    }

    [Fact]
    public async Task A_large_answer_is_written_in_batches()
    {
        var moves = Enumerable.Range(1, 1201).Select(i => Move(i, 1605, 1601)).ToList();
        Assert.Equal(1201, await Save(G6, moves));
        Assert.Equal(0, await Save(G6, moves));
        Assert.Equal(1200, await Save(G6, [moves[0]]));
        Assert.Equal([1L], await Uids());
    }

    [Fact]
    public async Task A_player_stored_under_other_kingdoms_is_updated_in_place()
    {
        await Save(G1, [Move(1, 100, 101)]);
        Assert.Equal(1, await Save(G6, [Move(1, 1605, 1601)]));
        Assert.Equal(1601, (await _store.MovesOfAsync(Month, 1601, CancellationToken.None)).Single().ToKid);
        Assert.Equal([1L], await Uids());
    }

    [Fact]
    public async Task A_kingdom_answer_replaces_only_that_kingdoms_moves()
    {
        await Save(G6, [Move(1, 1605, 1601), Move(2, 1601, 1500), Move(3, 1500, 1427)]);
        await _store.SaveKingdomAsync(Month, 1601, [Move(4, 1430, 1601)], T0, T0.AddHours(1), CancellationToken.None);
        Assert.Equal([3L, 4L], await Uids());
    }

    private Task SaveKingdom(int kid, DateTime started, params TransferMove[] moves) =>
        _store.SaveKingdomAsync(Month, kid, moves, started, started, CancellationToken.None);

    private async Task<TransferMove> Single(int kid) => (await _store.MovesOfAsync(Month, kid, CancellationToken.None)).Single();

    // Two kingdoms without a group load at the same time: the answer whose read started earlier may finish after the later one.

    [Fact]
    public async Task An_older_answer_finishing_later_does_not_delete()
    {
        await SaveKingdom(2001, T0.AddHours(1), Move(1, 2000, 2001));

        await SaveKingdom(2000, T0);

        Assert.Equal([1L], await Uids());
    }

    [Fact]
    public async Task An_older_answer_finishing_later_does_not_bring_back_a_dropped_move()
    {
        await SaveKingdom(2000, T0.AddHours(-1), Move(1, 2000, 2001));
        await SaveKingdom(2001, T0.AddHours(1));

        await SaveKingdom(2000, T0, Move(1, 2000, 2001), Move(2, 2000, 2001), Move(3, 2000, 2002));

        Assert.Equal([3L], await Uids()); // only what no newer read covers is added
    }

    [Fact]
    public async Task An_older_answer_finishing_later_does_not_overwrite()
    {
        await SaveKingdom(2001, T0.AddHours(1), Move(1, 2000, 2001, power: 200), Move(2, 3000, 2001));

        // The first has an end in the newer kingdom, the second moved on from it in what the older answer saw.
        await SaveKingdom(2000, T0, Move(1, 2000, 2001, power: 100), Move(2, 2000, 2002));

        Assert.Equal(200, (await _store.MovesOfAsync(Month, 2001, CancellationToken.None)).Single(m => m.Uid == 1).Power);
        Assert.Equal(3000, (await _store.MovesOfAsync(Month, 2001, CancellationToken.None)).Single(m => m.Uid == 2).FromKid);
    }

    [Fact]
    public async Task An_answer_that_started_later_still_deletes_adds_and_overwrites()
    {
        await SaveKingdom(2001, T0, Move(1, 2000, 2001), Move(2, 2000, 2001));

        await SaveKingdom(2000, T0.AddHours(1), Move(2, 2000, 2001, power: 200), Move(3, 2000, 2001));

        Assert.Equal([2L, 3L], await Uids());
        Assert.Equal(200, (await _store.MovesOfAsync(Month, 2000, CancellationToken.None)).Single(m => m.Uid == 2).Power);
    }

    [Fact]
    public async Task A_kingdom_read_time_and_outcome_never_move_back()
    {
        await _store.SaveKingdomAsync(Month, 2000, [Move(1, 2000, 2001)], T0.AddHours(1), T0.AddHours(1), CancellationToken.None);

        await SaveKingdom(2000, T0);
        await _store.SaveLoadResultAsync(Month, 2000, TransferLoadOutcome.Failed, T0, CancellationToken.None);

        Assert.Equal([1L], await Uids());
        Assert.Equal(new TransferCoverage(T0.AddHours(1), T0.AddHours(1), null, TransferLoadOutcome.Ok), await Coverage(2000));
        Assert.Equal(T0.AddHours(1), await _db.ExecuteScalarAsync<DateTime>("SELECT source_updated_utc FROM transfer_loads WHERE kid = 2000"));
    }

    [Fact]
    public async Task A_read_that_finishes_after_a_later_failure_keeps_the_failure_as_the_last_attempt()
    {
        await _store.SaveLoadResultAsync(Month, 2000, TransferLoadOutcome.Failed, T0.AddHours(1), CancellationToken.None);

        await SaveKingdom(2000, T0, Move(1, 2000, 2001));

        Assert.Equal(new TransferCoverage(T0, T0.AddHours(1), null, TransferLoadOutcome.Failed), await Coverage(2000));
        Assert.Equal([1L], await Uids());
    }

    [Fact]
    public async Task A_group_read_counts_as_newer_for_its_whole_range()
    {
        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        await Save(G6, [Move(1, 1605, 1601)], now: T0.AddHours(1));

        await SaveKingdom(1601, T0);
        Assert.Equal([1L], await Uids());

        await Save(G6, [], now: T0.AddMinutes(30), sourceUpdated: T0);
        Assert.Equal([1L], await Uids());
        var group = (await _store.WindowsAsync(CancellationToken.None))[0].Groups.Single();
        Assert.Equal(T0.AddHours(1), group.ReadUtc);
        Assert.Equal(1, await _db.ExecuteScalarAsync<int>("SELECT moves FROM transfer_groups WHERE month = @Month", new { Month }));
        Assert.Null(await _db.ExecuteScalarAsync<DateTime?>("SELECT source_updated_utc FROM transfer_groups WHERE month = @Month", new { Month }));
    }

    [Fact]
    public async Task An_older_group_answer_leaves_what_a_newer_kingdom_load_covers()
    {
        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        await SaveKingdom(1601, T0.AddHours(1), Move(1, 1605, 1601));

        await Save(G6, [Move(2, 1605, 1601), Move(3, 1500, 1427)]);

        Assert.Equal([1L, 3L], await Uids());
    }

    [Fact]
    public async Task Two_saves_at_the_same_time_wait_for_each_other_and_end_with_the_newer_state()
    {
        await _store.SaveIndexAsync([Window(Month)], T0, CancellationToken.None);

        Task older, newer;
        await using (var other = await _db.OpenAsync())
        {
            // Another writer holds the month: neither save may read or write before it is done.
            await using var held = await other.BeginTransactionAsync();
            await other.ExecuteAsync("SELECT month FROM transfer_windows WHERE month = @Month FOR UPDATE", new { Month }, held);

            newer = SaveKingdom(2001, T0.AddHours(1), Move(1, 2000, 2001, power: 200));
            older = SaveKingdom(2000, T0, Move(2, 2000, 2001));
            await Task.Delay(500);
            Assert.False(newer.IsCompleted);
            Assert.False(older.IsCompleted);
            await held.CommitAsync();
        }

        await Task.WhenAll(older, newer);

        // Either order of the two ends the same: the older answer's move has an end in the newer kingdom, whose answer lacks it.
        Assert.Equal([1L], await Uids());
        Assert.Equal(T0.AddHours(1), (await Coverage(2001)).ReadUtc);
    }

    [Fact]
    public async Task Coverage_says_who_covers_the_kingdom()
    {
        Assert.Equal(new TransferCoverage(null, null, null, null), await Coverage(1601));

        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        Assert.Equal(new TransferCoverage(null, null, 6, null), await Coverage(1601));

        await Save(G6, [], now: T0.AddHours(2));
        Assert.Equal(new TransferCoverage(T0.AddHours(2), T0.AddHours(2), 6, null), await Coverage(1601));

        // Its own load: alone, older than the group's read, and newer than it.
        await _store.SaveKingdomAsync(Month, 2000, [], null, T0.AddHours(1), CancellationToken.None);
        Assert.Equal(new TransferCoverage(T0.AddHours(1), T0.AddHours(1), null, TransferLoadOutcome.Ok), await Coverage(2000));
        await _store.SaveKingdomAsync(Month, 1601, [], null, T0.AddHours(1), CancellationToken.None);
        Assert.Equal(new TransferCoverage(T0.AddHours(2), T0.AddHours(2), 6, TransferLoadOutcome.Ok), await Coverage(1601));
        await _store.SaveKingdomAsync(Month, 1601, [], null, T0.AddHours(3), CancellationToken.None);
        Assert.Equal(new TransferCoverage(T0.AddHours(3), T0.AddHours(3), 6, TransferLoadOutcome.Ok), await Coverage(1601));
    }

    [Theory]
    [InlineData(TransferLoadOutcome.Failed)]
    [InlineData(TransferLoadOutcome.NotFound)]
    public async Task A_load_without_moves_keeps_the_good_answer_and_its_time(string outcome)
    {
        await _store.SaveKingdomAsync(Month, 2000, [Move(1, 2000, 2001)], T0, T0, CancellationToken.None);
        await _store.SaveLoadResultAsync(Month, 2000, outcome, T0.AddHours(1), CancellationToken.None);

        Assert.Equal([1L], await Uids());
        Assert.Equal(new TransferCoverage(T0, T0.AddHours(1), null, outcome), await Coverage(2000));
        Assert.Equal(T0, await _db.ExecuteScalarAsync<DateTime>("SELECT source_updated_utc FROM transfer_loads WHERE kid = 2000"));
        Assert.Equal(T0, (await _store.CountsAsync(CancellationToken.None)).LastReadUtc);
    }

    [Fact]
    public async Task A_first_load_that_fails_is_tried_but_never_read()
    {
        await _store.SaveLoadResultAsync(Month, 2001, TransferLoadOutcome.NotFound, T0, CancellationToken.None);
        Assert.Equal(new TransferCoverage(null, T0, null, TransferLoadOutcome.NotFound), await Coverage(2001));
        Assert.Null((await _store.CountsAsync(CancellationToken.None)).LastReadUtc);
    }

    [Fact]
    public async Task Kingdom_1427_and_1689_are_inside_group_6_and_1690_is_not()
    {
        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        Assert.Equal(6, (await Coverage(1427)).Group);
        Assert.Equal(6, (await Coverage(1689)).Group);
        Assert.Null((await Coverage(1690)).Group);
        Assert.Null((await Coverage(1426)).Group);
    }

    [Fact]
    public async Task The_ranking_adds_up_both_directions()
    {
        await _store.SaveIndexAsync([Window(Month, G1, G6)], T0, CancellationToken.None);
        await Save(G6, [Move(1, 1605, 1601, power: 512_000_000)]);
        await Save(G1, [Move(2, 100, 101, power: null)]);

        var all = await _store.RankingAsync(Month, null, [], CancellationToken.None);
        Assert.Equal([1601, 100, 101, 1605], all.Select(t => t.Kid));
        Assert.Equal(new KingdomTransferTotals(1601, 1, 0, 512_000_000, 0), all[0]);
        Assert.Equal((1, 512_000_000L), (all[0].Net, all[0].NetPower));
        Assert.Equal(new KingdomTransferTotals(1605, 0, 1, 0, 512_000_000), all[^1]);
        Assert.Equal((-1, -512_000_000L), (all[^1].Net, all[^1].NetPower));

        var group = await _store.RankingAsync(Month, 6, [], CancellationToken.None);
        Assert.Equal([1601, 1605], group.Select(t => t.Kid));
    }

    [Fact]
    public async Task The_ranking_says_how_many_counted_moves_have_no_known_power()
    {
        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        await Save(G6, [Move(1, 1605, 1601, power: null), Move(2, 1605, 1601, power: null), Move(3, 1601, 1500, power: 2)]);

        var all = await _store.RankingAsync(Month, null, [1002], CancellationToken.None);

        Assert.Equal([(1500, 0), (1601, 1), (1605, 1)], all.OrderBy(t => t.Kid).Select(t => (t.Kid, t.UnknownPower)));
    }

    [Fact]
    public async Task Only_the_kingdoms_of_a_group_that_was_read_are_ranked()
    {
        // Group 1 is listed and unread; a page load stored one kingdom of it, and one kingdom of no group.
        await _store.SaveIndexAsync([Window(Month, G1, G6)], T0, CancellationToken.None);
        await Save(G6, [Move(1, 1605, 1601)]);
        await _store.SaveKingdomAsync(Month, 100, [Move(2, 100, 900)], null, T0, CancellationToken.None);

        Assert.Equal([1601, 1605], (await _store.RankingAsync(Month, null, [], CancellationToken.None)).Select(t => t.Kid));
        Assert.Empty(await _store.RankingAsync(Month, 1, [], CancellationToken.None));
        Assert.Equal([1601, 1605], (await _store.RankingAsync(Month, 6, [], CancellationToken.None)).Select(t => t.Kid));
    }

    [Fact]
    public async Task The_moves_of_a_kingdom_are_strongest_first()
    {
        await Save(G6, [Move(1, 1605, 1601, power: 5), Move(2, 1601, 1500, power: 9), Move(3, 1500, 1427), Move(4, 1430, 1601, power: null)]);
        Assert.Equal([2L, 1L, 4L], (await _store.MovesOfAsync(Month, 1601, CancellationToken.None)).Select(m => m.Uid));
    }

    [Fact]
    public async Task A_move_within_one_kingdom_is_listed_once()
    {
        await Save(G6, [Move(1, 1601, 1601, power: 5), Move(2, 1601, 1500, power: 5), Move(3, 1500, 1601, power: 5)]);
        Assert.Equal([1L, 2L, 3L], (await _store.MovesOfAsync(Month, 1601, CancellationToken.None)).Select(m => m.Uid));
    }

    [Fact]
    public async Task The_ranking_does_not_count_removed_players()
    {
        await _store.SaveIndexAsync([Window(Month, G6)], T0, CancellationToken.None);
        await Save(G6, [Move(1, 1605, 1601, power: 7), Move(2, 1605, 1601, power: 100), Move(3, 1601, 1500, power: 2)]);

        var all = await _store.RankingAsync(Month, null, [1002], CancellationToken.None);

        Assert.Equal(
            [new(1601, 1, 1, 7, 2), new(1500, 1, 0, 2, 0), new KingdomTransferTotals(1605, 0, 1, 0, 7)],
            all.OrderByDescending(t => t.NetPower).ThenBy(t => t.Kid).ToList()
        );
        Assert.Equal([1601, 1500, 1605], all.Select(t => t.Kid));
    }

    [Fact]
    public async Task Overlapping_ranges_never_count_a_move_twice()
    {
        // As after the source regrouped: kingdoms 150 to 200 lie in both read ranges.
        var low = new TransferGroupRow(1, 1, 200, null);
        var high = new TransferGroupRow(2, 150, 300, null);
        var apart = new TransferGroupRow(3, 400, 500, null);
        await _store.SaveIndexAsync([Window(Month, low, high, apart)], T0, CancellationToken.None);
        await Save(low, [Move(1, 160, 170)]);
        await Save(high, [Move(1, 160, 170), Move(2, 250, 290)]);
        await Save(apart, [Move(3, 450, 460)]);
        await _store.SaveKingdomAsync(Month, 350, [Move(4, 350, 900)], null, T0, CancellationToken.None);

        var all = await _store.RankingAsync(Month, null, [], CancellationToken.None);

        Assert.Equal([170, 290, 460, 160, 250, 450], all.Select(t => t.Kid));
        Assert.Equal(new KingdomTransferTotals(170, 1, 0, 100, 0), all[0]);
        Assert.Equal(new KingdomTransferTotals(160, 0, 1, 0, 100), all[3]);
    }

    [Fact]
    public async Task The_moves_of_a_kingdom_are_not_found_by_reading_the_month()
    {
        foreach (var month in new[] { "2026-09", Month })
            await Save(G6, [.. Enumerable.Range(1, 3000).Select(i => Move(i, 1427 + i % 260, 1427 + (i + 7) % 260))], month: month);
        await _db.QueryAsync<string>("ANALYZE TABLE transfer_moves");

        var plan = await _db.QueryAsync<ExplainRow>("EXPLAIN " + TransferStore.MovesOfSql, new { month = Month, kid = 1601 });
        var read = plan.Where(r => r.Table == "transfer_moves").Select(r => r.Key).ToList();

        Assert.Equal(["ix_transfer_moves_to", "ix_transfer_moves_from"], read);
    }

    private sealed class ExplainRow
    {
        public string? Table { get; set; }
        public string? Key { get; set; }
    }

    [Fact]
    public async Task An_opt_out_deletes_by_governor_id_and_by_uid()
    {
        // uid 1 has governor id 1001 and so on; the third row is matched by uid alone.
        await Save(G6, [Move(1, 1605, 1601), Move(2, 1605, 1601), Move(3, 1605, 1601), Move(4, 1605, 1601)]);
        var events = _f.Services.GetRequiredService<IDomainEventPublisher>();

        await events.PublishAsync(new PlayerOptedOut("1001", null, RemovalSources.Owner, T0));
        Assert.Equal([2L, 3L, 4L], await Uids());

        await events.PublishAsync(new PlayerOptedOut("999999", "3", RemovalSources.Owner, T0));
        Assert.Equal([2L, 4L], await Uids());
    }

    [Fact]
    public async Task Accepting_a_removal_deletes_the_stored_moves_without_any_handler()
    {
        await Save(G6, [Move(1, 1605, 1601), Move(2, 1605, 1601)]);
        var removals = new PlayerRemovals(_db, TimeProvider.System, new SilentPublisher());
        var id = (await removals.RequestAsync("1001", null, "x", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        Assert.Equal([2L], await Uids());
    }

    [Fact]
    public async Task Moves_saved_after_a_removal_are_deleted_by_the_sweep()
    {
        // By governor ID (with a leading zero, as a form may give it), and by the uid alone.
        await _db.ExecuteAsync(
            "INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES ('01001', NULL, @T0), ('999999', '2', @T0), ('not a number', NULL, @T0)",
            new { T0 }
        );
        await Save(G6, [Move(1, 1605, 1601), Move(2, 1605, 1601), Move(3, 1605, 1601)]);

        Assert.Equal(2, await _store.DeleteRemovedAsync(CancellationToken.None));
        Assert.Equal([3L], await Uids());
        Assert.Equal(0, await _store.DeleteRemovedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Purge_removes_older_months_only()
    {
        foreach (var month in new[] { "2026-07", "2026-09", Month })
        {
            await _store.SaveIndexAsync([Window(month, G6)], T0, CancellationToken.None);
            await Save(G6, [Move(1, 1605, 1601)], month: month);
            await _store.SaveKingdomAsync(month, 2000, [Move(2, 2000, 2001)], null, T0, CancellationToken.None);
        }

        Assert.Equal(10, await _store.PurgeAsync("2026-11", CancellationToken.None));

        Assert.Equal([Month], (await _store.WindowsAsync(CancellationToken.None)).Select(w => w.Month));
        foreach (var table in new[] { "transfer_groups", "transfer_moves", "transfer_loads" })
            Assert.Equal([Month], await _db.QueryAsync<string>($"SELECT DISTINCT month FROM {table}"));
        Assert.Equal(new TransferStoreCounts(1, 1, 2, T0), await _store.CountsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_quota_planner_counts_the_groups_of_the_newest_month_that_has_them()
    {
        await _store.SaveIndexAsync([Window("2026-07", G1), Window("2026-09", G1, G6), Window(Month)], T0, CancellationToken.None);
        var facts = ActivatorUtilities.CreateInstance<QuotaFactsService>(_f.Services);
        Assert.Equal(2, (await facts.GetAsync()).TransferGroups);
    }

    private sealed class SilentPublisher : IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent => Task.CompletedTask;
    }
}
