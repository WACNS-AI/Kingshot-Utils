using System.Text.Json.Nodes;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.History;

public class SnapshotRecorderTests : IClassFixture<SiteFactory>
{
    internal static readonly string[] Tables =
    [
        "player_snapshots",
        "alliance_snapshots",
        "alliance_roster_days",
        "alliance_roster_complete",
        "kingdom_snapshots",
    ];

    private readonly IMySqlDb _db;
    private readonly StoredResourceStore _store;

    public SnapshotRecorderTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var t in Tables)
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        _db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _store = new StoredResourceStore(
            _db,
            snapshots: new SnapshotRecorder(_db, privacy: f.Services.GetRequiredService<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>())
        );
    }

    private static StoredCopy Copy(
        string key,
        string json,
        DateTimeOffset at,
        int age = 0,
        MightPulseStatus status = MightPulseStatus.Ok
    ) => new(key, json, status, at, age, null, null);

    private static readonly DateTimeOffset Nov14 = new(2026, 11, 14, 10, 0, 0, TimeSpan.Zero);

    private Task<long> Count(string table, string where = "1=1", object? args = null) =>
        _db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM {table} WHERE {where}", args);

    [Fact]
    public async Task Alliance_copy_records_alliance_roster_and_members()
    {
        var json = TestFixtures.Read("alliance_full.json");
        var members = JsonNode.Parse(json)!["members"]!.AsArray().Count;

        await _store.SaveAsync(Copy("alliance:1241:NAM", json, Nov14));

        Assert.Equal(1, await Count("alliance_snapshots", "aid = 125000066 AND day = '2026-11-14' AND tag = 'NAM' AND kid = 1241"));
        Assert.Equal(members, await Count("alliance_roster_days", "aid = 125000066 AND day = '2026-11-14'"));
        Assert.Equal(1, await Count("alliance_roster_complete", "aid = 125000066 AND day = '2026-11-14'"));
        Assert.Equal(1, await Count("player_snapshots", "uid = 34161186 AND alliance_aid = 125000066 AND alliance_tag = 'NAM'"));
    }

    [Fact]
    public async Task Player_copy_records_one_row_on_its_data_day()
    {
        await _store.SaveAsync(
            Copy(
                "player:governor:183828662",
                TestFixtures.Read("player_full.json"),
                new DateTimeOffset(2026, 11, 14, 0, 30, 0, TimeSpan.Zero),
                7200
            )
        );

        Assert.Equal(1, await Count("player_snapshots"));
        Assert.Equal(
            1,
            await Count(
                "player_snapshots",
                "uid = 45100435 AND day = '2026-11-13' AND governor_id = 183828662 AND power = 1032701402 AND kills = 48739416 AND tc_level = 70 AND alliance_tag = 'ULU' AND alliance_aid = 125000018"
            )
        );
    }

    [Fact]
    public async Task Kingdom_copy_records_kingdom_row()
    {
        await _store.SaveAsync(Copy("kingdom:1241", TestFixtures.Read("kingdom_boards.json"), Nov14));

        Assert.Equal(
            1,
            await Count(
                "kingdom_snapshots",
                "kid = 1241 AND day = '2026-11-14' AND power = 112926057630 AND player_count = 2245 AND alliance_count = 442 "
                    + "AND hero_power = 789628074 AND troop_power = 26155464543 AND building_power = 899039454 AND research_power = 2353515353 "
                    + "AND pet_power = 1947788640 AND master_power = 1792938860 AND active_players = 1018"
            )
        );
    }

    [Fact]
    public async Task Older_data_never_overwrites_newer_on_the_same_day()
    {
        var original = TestFixtures.Read("player_full.json");
        var edited = JsonNode.Parse(original)!;
        edited["player"]!["power"] = 2000;
        var noon = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);

        await _store.SaveAsync(Copy("player:governor:183828662", edited.ToJsonString(), noon));
        await _store.SaveAsync(Copy("player:governor:183828662", original, noon.AddHours(3), 6 * 3600)); // data from 09:00

        Assert.Equal(2000, await _db.ExecuteScalarAsync<long>("SELECT power FROM player_snapshots WHERE uid = 45100435"));
    }

    [Fact]
    public async Task Newer_data_replaces_older_on_the_same_day()
    {
        var original = TestFixtures.Read("player_full.json");
        var edited = JsonNode.Parse(original)!;
        edited["player"]!["power"] = 2000;
        var morning = new DateTimeOffset(2026, 11, 14, 9, 0, 0, TimeSpan.Zero);

        await _store.SaveAsync(Copy("player:governor:183828662", original, morning));
        await _store.SaveAsync(Copy("player:governor:183828662", edited.ToJsonString(), morning.AddHours(3)));

        Assert.Equal(2000, await _db.ExecuteScalarAsync<long>("SELECT power FROM player_snapshots WHERE uid = 45100435"));
    }

    [Fact]
    public async Task Partial_roster_records_no_membership()
    {
        var node = JsonNode.Parse(TestFixtures.Read("alliance_full.json"))!;
        node["member_count"] = 200;

        await _store.SaveAsync(Copy("alliance:1241:NAM", node.ToJsonString(), Nov14));

        Assert.Equal(1, await Count("alliance_snapshots"));
        Assert.True(await Count("player_snapshots") > 0);
        Assert.Equal(0, await Count("alliance_roster_complete"));
        Assert.Equal(0, await Count("alliance_roster_days"));
    }

    [Fact]
    public async Task Rows_without_uid_or_aid_are_skipped_and_never_throw()
    {
        var node = JsonNode.Parse(TestFixtures.Read("alliance_full.json"))!;
        node["aid"] = null;
        node["alliance"]!["aid"] = null;
        var members = node["members"]!.AsArray();
        members[0]!["uid"] = null;

        await _store.SaveAsync(Copy("alliance:1241:NAM", node.ToJsonString(), Nov14));

        Assert.Equal(0, await Count("alliance_snapshots"));
        Assert.Equal(0, await Count("alliance_roster_days"));
        Assert.Equal(members.Count - 1, await Count("player_snapshots"));
        Assert.NotNull(await _store.GetAsync("alliance:1241:NAM"));
    }

    [Fact]
    public async Task Non_ok_copies_record_nothing()
    {
        await _store.SaveAsync(
            Copy("player:governor:183828662", TestFixtures.Read("player_full.json"), Nov14, status: MightPulseStatus.NotFound)
        );

        foreach (var t in Tables)
            Assert.Equal(0, await Count(t));
    }

    [Fact]
    public async Task Removed_players_are_not_recorded_even_inside_a_roster()
    {
        // KungfuQwerty (uid 34161186, governor 134423818) is on the removal list.
        await _db.ExecuteAsync(
            "INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES ('134423818', NULL, UTC_TIMESTAMP(6)) "
                + "ON DUPLICATE KEY UPDATE removed_utc = removed_utc"
        );
        try
        {
            var site = new SnapshotRecorder(_db, privacy: new Kingshot_Utils.Features.Privacy.PlayerPrivacy(new PlayerRemovals(_db, TimeProvider.System, new NoEvents())));
            var store = new StoredResourceStore(_db, snapshots: site);

            await store.SaveAsync(Copy("alliance:1241:NAM", TestFixtures.Read("alliance_full.json"), Nov14));

            Assert.Equal(0, await Count("player_snapshots", "uid = 34161186"));
            Assert.Equal(0, await Count("alliance_roster_days", "uid = 34161186"));
            Assert.True(await Count("player_snapshots") > 0);
        }
        finally
        {
            await _db.ExecuteAsync("DELETE FROM player_removals WHERE governor_id = '134423818'");
        }
    }

    private sealed class NoEvents : Kingshot_Utils.DomainEvents.IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : Kingshot_Utils.DomainEvents.IDomainEvent => Task.CompletedTask;
    }
}
