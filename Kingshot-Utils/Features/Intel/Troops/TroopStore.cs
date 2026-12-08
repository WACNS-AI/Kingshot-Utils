using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Intel.Troops;

/// <summary>A player's stored tiers and the data time they are as of.</summary>
public sealed record StoredTroops(PlayerTroops Troops, DateTime DataUtc);

/// <summary>The <c>player_troops</c> table: latest tiers per player, newer data wins. Never reads <c>PlayerRemovals</c>; callers filter through <c>IPlayerPrivacy</c>.</summary>
public sealed class TroopStore(IMySqlDb db)
{
    private sealed class Row
    {
        public long Uid { get; set; }
        public int? InfantryTier { get; set; }
        public int? InfantryTg { get; set; }
        public int? CavalryTier { get; set; }
        public int? CavalryTg { get; set; }
        public int? ArcherTier { get; set; }
        public int? ArcherTg { get; set; }
        public DateTime DataUtc { get; set; }
    }

    /// <summary>Saves the tiers of one player; an older copy never replaces newer data, and a type the copy does not carry keeps its stored value.</summary>
    public Task UpsertAsync(long uid, DateTime dataUtc, PlayerTroops t, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO player_troops (uid, data_utc, infantry_tier, infantry_tg, cavalry_tier, cavalry_tg, archer_tier, archer_tg, best_tier)
            VALUES (@uid, @dataUtc, @it, @ig, @ct, @cg, @at, @ag, @best) AS new
            ON DUPLICATE KEY UPDATE
                infantry_tier = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.infantry_tier, player_troops.infantry_tier), player_troops.infantry_tier),
                infantry_tg = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.infantry_tg, player_troops.infantry_tg), player_troops.infantry_tg),
                cavalry_tier = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.cavalry_tier, player_troops.cavalry_tier), player_troops.cavalry_tier),
                cavalry_tg = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.cavalry_tg, player_troops.cavalry_tg), player_troops.cavalry_tg),
                archer_tier = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.archer_tier, player_troops.archer_tier), player_troops.archer_tier),
                archer_tg = IF(new.data_utc >= player_troops.data_utc, COALESCE(new.archer_tg, player_troops.archer_tg), player_troops.archer_tg),
                best_tier = IF(
                    new.data_utc >= player_troops.data_utc,
                    NULLIF(GREATEST(
                        COALESCE(new.infantry_tier, player_troops.infantry_tier, 0),
                        COALESCE(new.cavalry_tier, player_troops.cavalry_tier, 0),
                        COALESCE(new.archer_tier, player_troops.archer_tier, 0)), 0),
                    player_troops.best_tier),
                data_utc = GREATEST(new.data_utc, player_troops.data_utc)
            """,
            new
            {
                uid,
                dataUtc,
                it = t.Infantry.Tier,
                ig = t.Infantry.Truegold,
                ct = t.Cavalry.Tier,
                cg = t.Cavalry.Truegold,
                at = t.Archer.Tier,
                ag = t.Archer.Truegold,
                best = t.BestTier,
            },
            ct
        );

    /// <summary>The stored tiers by uid; a player with none stored is absent (the badge row says "not available yet", never zero).</summary>
    public async Task<IReadOnlyDictionary<long, StoredTroops>> GetManyAsync(IReadOnlyCollection<long> uids, CancellationToken ct = default)
    {
        var result = new Dictionary<long, StoredTroops>();
        foreach (var chunk in uids.Distinct().Chunk(500))
        {
            var rows = await db.QueryAsync<Row>(
                "SELECT uid AS Uid, infantry_tier AS InfantryTier, infantry_tg AS InfantryTg, cavalry_tier AS CavalryTier, cavalry_tg AS CavalryTg, "
                    + "archer_tier AS ArcherTier, archer_tg AS ArcherTg, data_utc AS DataUtc FROM player_troops WHERE uid IN @uids",
                new { uids = chunk },
                ct: ct
            );
            foreach (var r in rows)
            {
                result[r.Uid] = new StoredTroops(
                    new PlayerTroops(
                        new TroopType(r.InfantryTier, r.InfantryTg),
                        new TroopType(r.CavalryTier, r.CavalryTg),
                        new TroopType(r.ArcherTier, r.ArcherTg)
                    ),
                    DateTime.SpecifyKind(r.DataUtc, DateTimeKind.Utc)
                );
            }
        }

        return result;
    }

    public async Task<StoredTroops?> GetAsync(long uid, CancellationToken ct = default) =>
        (await GetManyAsync([uid], ct)).GetValueOrDefault(uid);

    /// <summary>Removes a player's tiers (opt-out).</summary>
    public Task DeleteForPlayerAsync(long uid, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM player_troops WHERE uid = @uid", new { uid }, ct);
}
