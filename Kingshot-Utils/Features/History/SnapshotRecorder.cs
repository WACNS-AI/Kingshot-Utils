using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.History;

/// <summary>
/// Turns every saved MightPulse copy into history rows, the way <see cref="Search.SearchIndex"/> turns it into search rows:
/// a player page or batch, an alliance with its members, and a kingdom each become one row per entity per data day (the
/// UTC day of <see cref="StoredCopy.DataTime"/>). Older data never replaces newer data recorded for the same day. A roster
/// is stored as a membership set only when it is complete. Players on the removal list get no row. Recording never fails
/// the save that triggered it.
/// </summary>
[ListsPlayers(PrivacySurface.Profile)]
public sealed class SnapshotRecorder(
    IMySqlDb db,
    ILogger<SnapshotRecorder>? logger = null,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy? privacy = null,
    HistoryStore? history = null,
    Intel.Troops.TroopStore? troops = null
)
{
    private const int Chunk = 200;

    internal sealed record PlayerRow(
        long Uid,
        long? GovernorId,
        string? Name,
        int? Kid,
        long? AllianceAid,
        string? AllianceTag,
        long? Power,
        long? Kills,
        int? TcLevel,
        int? AllianceRank = null,
        uint? LocHash = null,
        Intel.Troops.PlayerTroops? Troops = null
    );

    public async Task RecordAsync(StoredCopy copy, CancellationToken ct = default)
    {
        if (copy.Status != MightPulseStatus.Ok)
            return;
        try
        {
            var day = DateOnly.FromDateTime(copy.DataTime.UtcDateTime);
            var dataUtc = copy.DataTime.UtcDateTime;
            switch (copy.Key.Split(':', 2)[0])
            {
                case "player":
                    await PlayersAsync(Player(JsonSerializer.Deserialize<PlayerDto>(copy.Json, MightPulseJson.Options)), day, dataUtc, ct);
                    break;
                case "players":
                    var batch = JsonSerializer.Deserialize<PlayersBatchDto>(copy.Json, MightPulseJson.Options);
                    await PlayersAsync((batch?.Players ?? []).SelectMany(Player).ToList(), day, dataUtc, ct);
                    break;
                case "alliance":
                    await AllianceAsync(JsonSerializer.Deserialize<AllianceDto>(copy.Json, MightPulseJson.Options), day, dataUtc, ct);
                    break;
                case "kingdom":
                    await KingdomAsync(JsonSerializer.Deserialize<KingdomDetailDto>(copy.Json, MightPulseJson.Options), day, dataUtc, ct);
                    break;
                case "kingdoms":
                    await KingdomsAsync(JsonSerializer.Deserialize<KingdomPage>(copy.Json, MightPulseJson.Options)?.Kingdoms, day, dataUtc, ct);
                    break;
            }

            // The Admin → History counts change with every snapshot row written.
            history?.InvalidateCounts();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Recording history from {ResourceKey} failed", copy.Key);
        }
    }

    private static IReadOnlyList<PlayerRow> Player(PlayerDto? p)
    {
        if (p is null || (p.Uid ?? p.Player?.Uid) is not { } uid)
            return [];
        var a = p.Alliance;
        return
        [
            new PlayerRow(
                uid,
                p.GovernorId ?? p.Player?.GovernorId,
                p.NickName,
                (int?)p.Kid,
                a?.Aid,
                string.IsNullOrWhiteSpace(a?.Abbr) ? null : a.Abbr,
                p.Power,
                p.Kills,
                p.TownCenterLevel,
                a?.Aid is null ? null : a.Rank,
                LocationHash.Of(p.Player?.X, p.Player?.Y),
                Intel.Troops.TroopsMapper.Map(p.Troops)
            ),
        ];
    }

    private async Task AllianceAsync(AllianceDto? a, DateOnly day, DateTime dataUtc, CancellationToken ct)
    {
        if (a is null)
            return;
        var aid = a.Aid ?? a.Info?.Aid;
        var kid = (int?)(a.Kid ?? a.Info?.Kid);
        var tag = a.Tag ?? a.Info?.Abbr;
        var memberCount = a.MemberCount ?? a.Info?.Count;
        var members = a.Members ?? [];

        var players = members
            .Where(m => m.Uid is not null)
            .Select(m => new PlayerRow(
                m.Uid!.Value,
                m.GovernorId,
                m.NickName,
                (int?)(m.Kid ?? kid),
                aid,
                string.IsNullOrWhiteSpace(tag) ? null : tag,
                m.Power,
                m.Kills,
                m.TownCenterLevel,
                m.AllianceRank
            ))
            .ToList();
        players = await WithoutRemovedAsync(players, ct);
        await UpsertPlayersAsync(players, day, dataUtc, ct);

        if (aid is null || kid is null || string.IsNullOrWhiteSpace(tag))
            return;
        await db.ExecuteAsync(
            """
            INSERT INTO alliance_snapshots (aid, day, kid, tag, name, power, member_count, data_utc)
            VALUES (@aid, @day, @kid, @tag, @name, @power, @members, @dataUtc) AS new
            ON DUPLICATE KEY UPDATE
                kid = IF(new.data_utc >= alliance_snapshots.data_utc, new.kid, alliance_snapshots.kid),
                tag = IF(new.data_utc >= alliance_snapshots.data_utc, new.tag, alliance_snapshots.tag),
                name = IF(new.data_utc >= alliance_snapshots.data_utc, COALESCE(new.name, alliance_snapshots.name), alliance_snapshots.name),
                power = IF(new.data_utc >= alliance_snapshots.data_utc, COALESCE(new.power, alliance_snapshots.power), alliance_snapshots.power),
                member_count = IF(new.data_utc >= alliance_snapshots.data_utc, COALESCE(new.member_count, alliance_snapshots.member_count), alliance_snapshots.member_count),
                data_utc = GREATEST(new.data_utc, alliance_snapshots.data_utc)
            """,
            new
            {
                aid,
                day = day.ToDateTime(TimeOnly.MinValue),
                kid,
                tag = Cap(tag, 20),
                name = Cap(a.Info?.Name, 100),
                power = a.Info?.Power,
                members = memberCount,
                dataUtc,
            },
            ct
        );

        // A short roster page would report the missing members as "left": only a complete roster is a membership set.
        var identifiable = members.Where(member => member.Uid is > 0).Select(member => member.Uid).Distinct().Count();
        if (identifiable == 0 || identifiable != members.Count || (memberCount is { } expected && identifiable < expected))
            return;
        await RosterAsync(aid.Value, day, dataUtc, players.Select(p => p.Uid).Distinct().ToList(), ct);
    }

    private Task RosterAsync(long aid, DateOnly day, DateTime dataUtc, IReadOnlyList<long> uids, CancellationToken ct) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                var d = day.ToDateTime(TimeOnly.MinValue);
                var existing = await conn.ExecuteScalarAsync<DateTime?>(
                    new CommandDefinition(
                        "SELECT data_utc FROM alliance_roster_complete WHERE aid = @aid AND day = @d FOR UPDATE",
                        new { aid, d },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (existing is { } e && e > dataUtc)
                    return; // a newer complete roster for this day is already stored
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "DELETE FROM alliance_roster_days WHERE aid = @aid AND day = @d",
                        new { aid, d },
                        tx,
                        cancellationToken: ct
                    )
                );
                foreach (var chunk in uids.Chunk(Chunk))
                {
                    var sql = new StringBuilder("INSERT INTO alliance_roster_days (aid, day, uid) VALUES ");
                    var args = new DynamicParameters(new { aid, d });
                    for (var i = 0; i < chunk.Length; i++)
                    {
                        if (i > 0)
                            sql.Append(',');
                        sql.Append(CultureInfo.InvariantCulture, $"(@aid,@d,@u{i})");
                        args.Add($"u{i}", chunk[i]);
                    }

                    await conn.ExecuteAsync(new CommandDefinition(sql.ToString(), args, tx, cancellationToken: ct));
                }

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO alliance_roster_complete (aid, day, data_utc) VALUES (@aid, @d, @dataUtc) AS new "
                            + "ON DUPLICATE KEY UPDATE data_utc = new.data_utc",
                        new
                        {
                            aid,
                            d,
                            dataUtc,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
            },
            ct
        );

    private Task KingdomAsync(KingdomDetailDto? k, DateOnly day, DateTime dataUtc, CancellationToken ct)
    {
        if (k?.Kingdom is not { } dto)
            return Task.CompletedTask;
        var kid = k.Kid ?? dto.Kid;
        return KingdomsAsync(kid is null ? [] : [dto with { Kid = kid }], day, dataUtc, ct);
    }

    private static readonly string[] KingdomColumns =
    [
        "power", "player_count", "alliance_count", "hero_power", "troop_power", "building_power", "research_power", "pet_power",
        "master_power", "active_players", "name", "age_days", "active_7d", "active_30d", "power_gain_7d", "tc_pushers_7d", "power_rank",
    ];

    /// <summary>One kingdom_snapshots row per listed kingdom; a field the copy lacks stays as it was (or null) and the UI hides it.</summary>
    private async Task KingdomsAsync(IReadOnlyList<KingdomDto>? kingdoms, DateOnly day, DateTime dataUtc, CancellationToken ct)
    {
        var rows = (kingdoms ?? []).Where(k => k.Kid is > 0 and <= int.MaxValue).GroupBy(k => k.Kid!.Value).Select(g => g.Last()).ToList();
        foreach (var chunk in rows.Chunk(Chunk))
        {
            var sql = new StringBuilder("INSERT INTO kingdom_snapshots (kid, day, " + string.Join(", ", KingdomColumns) + ", data_utc) VALUES ");
            var args = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var k = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@kid{i}, @day");
                for (var c = 0; c < KingdomColumns.Length; c++)
                    sql.Append(CultureInfo.InvariantCulture, $", @c{i}_{c}");
                sql.Append(", @dataUtc)");
                args.Add($"kid{i}", (int)k.Kid!.Value);
                object?[] values =
                [
                    k.Power, k.PlayerCount, k.AllianceCount, k.HeroPower, k.TroopPower, k.BuildingPower, k.ResearchPower, k.PetPower,
                    k.MasterPower, k.ActivePlayers, Cap(k.Name, 100), ToInt(k.AgeDays), k.Active7d, k.Active30d, k.PowerGain7d, k.TcPushers7d,
                    k.PowerRank,
                ];
                for (var c = 0; c < values.Length; c++)
                    args.Add($"c{i}_{c}", values[c]);
            }

            args.Add("day", day.ToDateTime(TimeOnly.MinValue));
            args.Add("dataUtc", dataUtc);
            // Same rule as every snapshot table: older data never replaces newer, a missing field never erases a stored one.
            const string newer = "new.data_utc >= kingdom_snapshots.data_utc";
            sql.Append(" AS new ON DUPLICATE KEY UPDATE ");
            foreach (var column in KingdomColumns)
                sql.Append(CultureInfo.InvariantCulture, $"{column} = IF({newer}, COALESCE(new.{column}, kingdom_snapshots.{column}), kingdom_snapshots.{column}), ");
            sql.Append("data_utc = GREATEST(new.data_utc, kingdom_snapshots.data_utc)");
            await db.ExecuteAsync(sql.ToString(), args, ct);
        }
    }

    private static int? ToInt(long? v) => v is >= int.MinValue and <= int.MaxValue ? (int)v.Value : null;

    private async Task PlayersAsync(IReadOnlyList<PlayerRow> rows, DateOnly day, DateTime dataUtc, CancellationToken ct)
    {
        var kept = await WithoutRemovedAsync(rows, ct);
        await UpsertPlayersAsync(kept, day, dataUtc, ct);
        // The troop tiers of a copy that carries them (opted-out players were dropped above); a copy without them leaves the stored tiers alone.
        if (troops is not null)
        {
            foreach (var r in kept.Where(r => r.Troops is not null))
                await troops.UpsertAsync(r.Uid, dataUtc, r.Troops!, ct);
        }
    }

    private async Task<List<PlayerRow>> WithoutRemovedAsync(IReadOnlyList<PlayerRow> rows, CancellationToken ct)
    {
        if (privacy is null)
            return rows.ToList();
        var kept = new List<PlayerRow>(rows.Count);
        foreach (var r in rows)
        {
            if (!await privacy.IsOptedOutAsync(r.GovernorId, r.Uid, ct))
                kept.Add(r);
        }

        return kept;
    }

    private async Task UpsertPlayersAsync(List<PlayerRow> rows, DateOnly day, DateTime dataUtc, CancellationToken ct)
    {
        var distinct = rows.GroupBy(r => r.Uid).Select(g => g.Last()).ToList();
        foreach (var chunk in distinct.Chunk(Chunk))
        {
            var sql = new StringBuilder(
                "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, kid, alliance_aid, alliance_tag, alliance_rank, power, kills, tc_level, loc_hash, data_utc) VALUES "
            );
            var args = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var r = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@u{i},@day,@g{i},@n{i},@k{i},@a{i},@t{i},@r{i},@p{i},@x{i},@c{i},@l{i},@dataUtc)");
                args.Add($"u{i}", r.Uid);
                args.Add($"g{i}", r.GovernorId);
                args.Add($"n{i}", Cap(r.Name, 100));
                args.Add($"k{i}", r.Kid);
                args.Add($"a{i}", r.AllianceAid);
                args.Add($"t{i}", Cap(r.AllianceTag, 20));
                args.Add($"p{i}", r.Power);
                args.Add($"x{i}", r.Kills);
                args.Add($"c{i}", r.TcLevel);
                args.Add($"r{i}", r.AllianceRank);
                args.Add($"l{i}", r.LocHash);
            }

            args.Add("day", day.ToDateTime(TimeOnly.MinValue));
            args.Add("dataUtc", dataUtc);
            // Every column is guarded by the data time; data_utc itself is assigned last so the guards read the old value.
            const string newer = "new.data_utc >= player_snapshots.data_utc";
            sql.Append(
                " AS new ON DUPLICATE KEY UPDATE "
                    + $"governor_id = IF({newer}, COALESCE(new.governor_id, player_snapshots.governor_id), player_snapshots.governor_id), "
                    + $"nick_name = IF({newer}, COALESCE(new.nick_name, player_snapshots.nick_name), player_snapshots.nick_name), "
                    + $"kid = IF({newer}, COALESCE(new.kid, player_snapshots.kid), player_snapshots.kid), "
                    + $"alliance_aid = IF({newer}, new.alliance_aid, player_snapshots.alliance_aid), "
                    + $"alliance_tag = IF({newer}, new.alliance_tag, player_snapshots.alliance_tag), "
                    + $"alliance_rank = IF({newer}, new.alliance_rank, player_snapshots.alliance_rank), "
                    + $"power = IF({newer}, COALESCE(new.power, player_snapshots.power), player_snapshots.power), "
                    + $"kills = IF({newer}, COALESCE(new.kills, player_snapshots.kills), player_snapshots.kills), "
                    + $"tc_level = IF({newer}, COALESCE(new.tc_level, player_snapshots.tc_level), player_snapshots.tc_level), "
                    + $"loc_hash = IF({newer}, COALESCE(new.loc_hash, player_snapshots.loc_hash), player_snapshots.loc_hash), "
                    + "data_utc = GREATEST(new.data_utc, player_snapshots.data_utc)"
            );
            await db.ExecuteAsync(sql.ToString(), args, ct);
        }
    }

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];
}
