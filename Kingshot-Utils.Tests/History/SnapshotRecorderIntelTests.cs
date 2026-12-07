using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.History;

/// <summary>What the recorder stores for the change feed (S4-a): alliance rank, location hash, the kingdom list, and the write time. Needs MySQL.</summary>
public class SnapshotRecorderIntelTests : IClassFixture<SiteFactory>
{
    private static readonly DateTimeOffset Nov14 = new(2026, 11, 14, 10, 0, 0, TimeSpan.Zero);

    private readonly IMySqlDb _db;
    private readonly SnapshotRecorder _recorder;

    public SnapshotRecorderIntelTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var t in SnapshotRecorderTests.Tables)
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        _recorder = new SnapshotRecorder(_db, privacy: f.Services.GetRequiredService<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>());
    }

    private static StoredCopy Copy(string key, string json, DateTimeOffset at) => new(key, json, MightPulseStatus.Ok, at, 0, null, null);

    private const string PlayerJson =
        """{"uid":501,"governor_id":9001,"player":{"uid":501,"governor_id":9001,"nick_name":"Aria","kid":240,"power":1000,"kills":5,"town_center_level":25,"x":12,"y":34,"alliance":{"aid":77,"abbr":"AAA","rank":4}}}""";

    [Fact]
    public async Task A_player_copy_stores_the_alliance_rank_and_a_location_hash_never_the_coordinates()
    {
        await _recorder.RecordAsync(Copy("player:governor:9001", PlayerJson, Nov14));

        var row = await _db.QuerySingleOrDefaultAsync<(int Rank, uint Hash)>("SELECT alliance_rank, loc_hash FROM player_snapshots WHERE uid = 501");
        Assert.Equal((4, LocationHash.Of(12, 34)!.Value), row);
        var columns = await _db.QueryAsync<string>("SELECT column_name FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'player_snapshots'");
        Assert.DoesNotContain(columns, c => c is "x" or "y" or "location");
    }

    [Fact]
    public async Task A_copy_without_a_location_keeps_the_hash_already_stored_and_older_data_never_replaces_newer()
    {
        await _recorder.RecordAsync(Copy("player:governor:9001", PlayerJson, Nov14));
        await _recorder.RecordAsync(Copy("player:governor:9001", PlayerJson.Replace("\"x\":12,\"y\":34,", ""), Nov14.AddHours(1)));
        Assert.Equal(LocationHash.Of(12, 34), await _db.ExecuteScalarAsync<uint?>("SELECT loc_hash FROM player_snapshots WHERE uid = 501"));

        await _recorder.RecordAsync(Copy("player:governor:9001", PlayerJson.Replace("\"x\":12,\"y\":34", "\"x\":99,\"y\":99").Replace("\"rank\":4", "\"rank\":1"), Nov14.AddHours(-1)));
        Assert.Equal((4, LocationHash.Of(12, 34)!.Value), await _db.QuerySingleOrDefaultAsync<(int, uint)>("SELECT alliance_rank, loc_hash FROM player_snapshots WHERE uid = 501"));
    }

    [Fact]
    public async Task Alliance_members_store_their_rank_from_the_roster()
    {
        const string json =
            """{"aid":77,"kid":240,"tag":"AAA","member_count":2,"members":[{"uid":1,"nick_name":"A","power":10,"alliance_rank":5},{"uid":2,"nick_name":"B","power":9,"alliance_rank":1}]}""";
        await _recorder.RecordAsync(Copy("alliance:240:AAA", json, Nov14));

        Assert.Equal(5, await _db.ExecuteScalarAsync<int>("SELECT alliance_rank FROM player_snapshots WHERE uid = 1"));
        Assert.Equal(1, await _db.ExecuteScalarAsync<int>("SELECT alliance_rank FROM player_snapshots WHERE uid = 2"));
    }

    [Fact]
    public async Task Every_snapshot_row_carries_the_time_it_was_written()
    {
        await _recorder.RecordAsync(Copy("player:governor:9001", PlayerJson, Nov14));
        var written = await _db.ExecuteScalarAsync<DateTime>("SELECT recorded_utc FROM player_snapshots WHERE uid = 501");
        Assert.True(Math.Abs((DateTime.UtcNow - written).TotalMinutes) < 60 * 24, "recorded_utc is the server's write time, not the data time (Nov 14)");
    }

    [Fact]
    public async Task A_kingdom_list_page_stores_one_row_per_kingdom_with_the_list_fields_and_leaves_missing_ones_null()
    {
        const string json =
            """{"ok":true,"page":1,"size":2,"kingdoms":[{"kid":240,"name":"Ember","player_count":900,"alliance_count":12,"power":5000,"age_days":120,"active_7d":400,"active_30d":700,"power_gain_7d":50,"tc_pushers_7d":30,"power_rank":3,"hero_power":1,"troop_power":2,"building_power":3,"research_power":4,"pet_power":5,"master_power":6,"active_players":410},{"kid":241,"player_count":100}]}""";
        await _recorder.RecordAsync(Copy("kingdoms:1:2", json, Nov14));

        var full = await _db.QuerySingleOrDefaultAsync<(string Name, int Age, long A7, long A30, long Gain, long Pushers, int Rank, long Hero, long Active)>(
            "SELECT name, age_days, active_7d, active_30d, power_gain_7d, tc_pushers_7d, power_rank, hero_power, active_players FROM kingdom_snapshots WHERE kid = 240 AND day = '2026-11-14'"
        );
        Assert.Equal(("Ember", 120, 400L, 700L, 50L, 30L, 3, 1L, 410L), full);
        var sparse = await _db.QuerySingleOrDefaultAsync<(long Players, string? Name, int? Age, long? Active)>("SELECT player_count, name, age_days, active_7d FROM kingdom_snapshots WHERE kid = 241");
        Assert.Equal((100L, null, null, null), sparse);
    }

    [Fact]
    public async Task A_kingdom_copy_fills_the_same_columns_and_a_later_list_without_a_field_does_not_erase_it()
    {
        const string detail = """{"ok":true,"kid":240,"kingdom":{"kid":240,"name":"Ember","age_days":120,"power_rank":3,"player_count":900}}""";
        await _recorder.RecordAsync(Copy("kingdom:240", detail, Nov14));
        await _recorder.RecordAsync(Copy("kingdoms:1:1", """{"kingdoms":[{"kid":240,"player_count":905}]}""", Nov14.AddHours(1)));

        var row = await _db.QuerySingleOrDefaultAsync<(string Name, int Age, int Rank, long Players)>("SELECT name, age_days, power_rank, player_count FROM kingdom_snapshots WHERE kid = 240");
        Assert.Equal(("Ember", 120, 3, 905L), row);
    }

    [Fact]
    public async Task A_changed_row_gets_a_newer_write_time_and_an_identical_one_does_not()
    {
        await _recorder.RecordAsync(Copy("kingdoms:1:1", """{"kingdoms":[{"kid":240,"player_count":900}]}""", Nov14));
        await _db.ExecuteAsync("UPDATE kingdom_snapshots SET recorded_utc = '2026-01-01 00:00:00.000000' WHERE kid = 240");

        await _recorder.RecordAsync(Copy("kingdoms:1:1", """{"kingdoms":[{"kid":240,"player_count":900}]}""", Nov14)); // same data, same time: no change
        Assert.Equal(new DateTime(2026, 1, 1), await _db.ExecuteScalarAsync<DateTime>("SELECT recorded_utc FROM kingdom_snapshots WHERE kid = 240"));

        await _recorder.RecordAsync(Copy("kingdoms:1:1", """{"kingdoms":[{"kid":240,"player_count":950}]}""", Nov14.AddHours(1)));
        Assert.True(await _db.ExecuteScalarAsync<DateTime>("SELECT recorded_utc FROM kingdom_snapshots WHERE kid = 240") > new DateTime(2026, 6, 1));
    }
}
