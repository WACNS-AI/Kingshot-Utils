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
    HistoryStore? history = null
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
        int? TcLevel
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
                p.TownCenterLevel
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
                m.TownCenterLevel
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
        var kid = (int?)(k?.Kid ?? k?.Kingdom?.Kid);
        if (kid is null)
            return Task.CompletedTask;
        return db.ExecuteAsync(
            """
            INSERT INTO kingdom_snapshots (kid, day, power, player_count, alliance_count, hero_power, troop_power, building_power,
                research_power, pet_power, master_power, active_players, data_utc)
            VALUES (@kid, @day, @power, @players, @alliances, @heroPower, @troopPower, @buildingPower,
                @researchPower, @petPower, @masterPower, @activePlayers, @dataUtc) AS new
            ON DUPLICATE KEY UPDATE
                power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.power, kingdom_snapshots.power), kingdom_snapshots.power),
                player_count = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.player_count, kingdom_snapshots.player_count), kingdom_snapshots.player_count),
                alliance_count = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.alliance_count, kingdom_snapshots.alliance_count), kingdom_snapshots.alliance_count),
                hero_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.hero_power, kingdom_snapshots.hero_power), kingdom_snapshots.hero_power),
                troop_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.troop_power, kingdom_snapshots.troop_power), kingdom_snapshots.troop_power),
                building_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.building_power, kingdom_snapshots.building_power), kingdom_snapshots.building_power),
                research_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.research_power, kingdom_snapshots.research_power), kingdom_snapshots.research_power),
                pet_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.pet_power, kingdom_snapshots.pet_power), kingdom_snapshots.pet_power),
                master_power = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.master_power, kingdom_snapshots.master_power), kingdom_snapshots.master_power),
                active_players = IF(new.data_utc >= kingdom_snapshots.data_utc, COALESCE(new.active_players, kingdom_snapshots.active_players), kingdom_snapshots.active_players),
                data_utc = GREATEST(new.data_utc, kingdom_snapshots.data_utc)
            """,
            new
            {
                kid,
                day = day.ToDateTime(TimeOnly.MinValue),
                power = k!.Kingdom?.Power,
                players = k.Kingdom?.PlayerCount,
                alliances = k.Kingdom?.AllianceCount,
                heroPower = k.Kingdom?.HeroPower,
                troopPower = k.Kingdom?.TroopPower,
                buildingPower = k.Kingdom?.BuildingPower,
                researchPower = k.Kingdom?.ResearchPower,
                petPower = k.Kingdom?.PetPower,
                masterPower = k.Kingdom?.MasterPower,
                activePlayers = k.Kingdom?.ActivePlayers,
                dataUtc,
            },
            ct
        );
    }

    private async Task PlayersAsync(IReadOnlyList<PlayerRow> rows, DateOnly day, DateTime dataUtc, CancellationToken ct) =>
        await UpsertPlayersAsync(await WithoutRemovedAsync(rows, ct), day, dataUtc, ct);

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
                "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, kid, alliance_aid, alliance_tag, power, kills, tc_level, data_utc) VALUES "
            );
            var args = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var r = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@u{i},@day,@g{i},@n{i},@k{i},@a{i},@t{i},@p{i},@x{i},@c{i},@dataUtc)");
                args.Add($"u{i}", r.Uid);
                args.Add($"g{i}", r.GovernorId);
                args.Add($"n{i}", Cap(r.Name, 100));
                args.Add($"k{i}", r.Kid);
                args.Add($"a{i}", r.AllianceAid);
                args.Add($"t{i}", Cap(r.AllianceTag, 20));
                args.Add($"p{i}", r.Power);
                args.Add($"x{i}", r.Kills);
                args.Add($"c{i}", r.TcLevel);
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
                    + $"power = IF({newer}, COALESCE(new.power, player_snapshots.power), player_snapshots.power), "
                    + $"kills = IF({newer}, COALESCE(new.kills, player_snapshots.kills), player_snapshots.kills), "
                    + $"tc_level = IF({newer}, COALESCE(new.tc_level, player_snapshots.tc_level), player_snapshots.tc_level), "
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
