using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>The <c>player_troops</c> table, the recorder's write into it and the opt-out delete. Needs MySQL (run in CI).</summary>
public class TroopStoreTests : IClassFixture<SiteFactory>
{
    private static readonly DateTime T0 = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private readonly IMySqlDb _db;
    private readonly TroopStore _store;

    public TroopStoreTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        _store = new TroopStore(_db);
        foreach (var t in new[] { "player_troops", "player_snapshots", "change_events" })
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
    }

    private static PlayerTroops Troops(int? it, int? ig, int? ct = null, int? cg = null, int? at = null, int? ag = null) =>
        new(new TroopType(it, ig), new TroopType(ct, cg), new TroopType(at, ag));

    [Fact]
    public async Task Upsert_stores_the_tiers_and_the_best_tier_and_reads_them_back()
    {
        await _store.UpsertAsync(7, T0, Troops(11, 3, 9, null, 10, 1));
        var stored = (await _store.GetAsync(7))!;
        Assert.Equal(new TroopType(11, 3), stored.Troops.Infantry);
        Assert.Equal(new TroopType(9, null), stored.Troops.Cavalry);
        Assert.Equal(11, await _db.ExecuteScalarAsync<int>("SELECT best_tier FROM player_troops WHERE uid = 7"));
        Assert.Null(await _store.GetAsync(8));
    }

    [Fact]
    public async Task Newer_data_wins_older_never_replaces_and_a_missing_type_keeps_its_stored_value()
    {
        await _store.UpsertAsync(7, T0, Troops(8, 1, 7, 0));
        await _store.UpsertAsync(7, T0.AddHours(-1), Troops(2, 0, 2, 0));
        Assert.Equal(8, (await _store.GetAsync(7))!.Troops.Infantry.Tier);

        await _store.UpsertAsync(7, T0.AddHours(1), Troops(null, null, 12, 2));
        var t = (await _store.GetAsync(7))!.Troops;
        Assert.Equal(new TroopType(8, 1), t.Infantry);
        Assert.Equal(new TroopType(12, 2), t.Cavalry);
        Assert.Equal(12, await _db.ExecuteScalarAsync<int>("SELECT best_tier FROM player_troops WHERE uid = 7"));
    }

    [Fact]
    public async Task The_recorder_writes_troops_from_a_player_copy_that_carries_them_and_leaves_them_alone_otherwise()
    {
        var recorder = new SnapshotRecorder(_db, troops: _store);
        const string with = """{"uid":501,"governor_id":9001,"player":{"uid":501,"governor_id":9001,"nick_name":"A","kid":240,"power":1},"troops":{"infantry":{"tier":10,"truegold":2}}}""";
        const string without = """{"uid":501,"governor_id":9001,"player":{"uid":501,"governor_id":9001,"nick_name":"A","kid":240,"power":2}}""";
        await recorder.RecordAsync(new StoredCopy("player:governor:9001", with, MightPulseStatus.Ok, new DateTimeOffset(T0), 0, null, null));
        await recorder.RecordAsync(new StoredCopy("player:governor:9001", without, MightPulseStatus.Ok, new DateTimeOffset(T0.AddHours(1)), 0, null, null));
        Assert.Equal(new TroopType(10, 2), (await _store.GetAsync(501))!.Troops.Infantry);
    }

    [Fact]
    public async Task The_opt_out_handler_deletes_the_players_troops()
    {
        await _store.UpsertAsync(1, T0, Troops(5, 0));
        await _store.UpsertAsync(2, T0, Troops(6, 0));
        var changes = new ChangeStore(_db);
        await new IntelOptOutHandler(changes, _store).HandleAsync(new PlayerOptedOut("1001", "1", RemovalSources.Owner, T0), CancellationToken.None);
        Assert.Null(await _store.GetAsync(1));
        Assert.NotNull(await _store.GetAsync(2));
    }

    [Fact]
    public async Task The_table_has_a_column_pair_for_every_troop_type()
    {
        var columns = (await _db.QueryAsync<string>("SELECT column_name FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'player_troops'")).ToHashSet();
        Assert.All(TroopTypes.All, type => Assert.Contains(type + "_tier", columns));
        Assert.All(TroopTypes.All, type => Assert.Contains(type + "_tg", columns));
    }
}
