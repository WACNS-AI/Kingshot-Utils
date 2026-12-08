using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Search;

public sealed record PlayerHit(
    long GovernorId,
    long? Uid,
    string NickName,
    int? Kid,
    string? AllianceTag,
    long? Power,
    DateTime UpdatedUtc,
    int? TcLevel = null
);

/// <summary>The filters of a player search (S3 §5.2): kingdom, alliance tag, power range and town-center range. A null part is not applied.</summary>
public sealed record PlayerFilter(int? Kid = null, string? AllianceTag = null, long? PowerMin = null, long? PowerMax = null, int? TcMin = null, int? TcMax = null)
{
    public bool IsEmpty => Kid is null && AllianceTag is null && PowerMin is null && PowerMax is null && TcMin is null && TcMax is null;

    public bool HasTc => TcMin is not null || TcMax is not null;
}

/// <summary>The filters of an alliance search: kingdom and power range.</summary>
public sealed record AllianceFilter(int? Kid = null, long? PowerMin = null, long? PowerMax = null)
{
    public bool IsEmpty => Kid is null && PowerMin is null && PowerMax is null;
}

public sealed record AllianceHit(int Kid, string Tag, long? Aid, string? Name, long? Power, int? MemberCount, DateTime UpdatedUtc);

/// <summary>
/// Name search over everything the site has stored. Every saved MightPulse copy is read for players and alliances
/// (a player page, a batch, an alliance with its members, a ranking board, a kingdom's boards) and upserted into
/// <c>search_players</c> / <c>search_alliances</c>. Indexing never fails the save that triggered it. Players on the removal
/// list (when one is registered) get no row, wherever they appear (a roster, a batch, a board).
/// </summary>
[ListsPlayers(PrivacySurface.Search)]
[ListsPlayers(PrivacySurface.Suggest)]
public sealed class SearchIndex(
    IMySqlDb db,
    TimeProvider time,
    ILogger<SearchIndex>? logger = null,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy? privacy = null
)
{
    private const string PowerBoardPlayers = "personal_power";
    private const string PowerBoardAlliances = "alliance_power";

    private sealed record PlayerRow(long GovernorId, long? Uid, string NickName, int? Kid, string? Tag, long? Power, bool TagKnown, int? Tc = null);

    private sealed record AllianceRow(int Kid, string Tag, long? Aid, string? Name, long? Power, int? Members);

    public async Task IndexAsync(StoredCopy copy, CancellationToken ct = default)
    {
        if (copy.Status != MightPulseStatus.Ok)
            return;
        try
        {
            var players = new List<PlayerRow>();
            var alliances = new List<AllianceRow>();
            Collect(copy.Key.Split(':', 2)[0], copy.Json, players, alliances);
            if (privacy is not null)
                players = await WithoutRemovedAsync(players, privacy, ct);
            await UpsertPlayersAsync(players, ct);
            await UpsertAlliancesAsync(alliances, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Indexing {ResourceKey} for search failed", copy.Key);
        }
    }

    private static async Task<List<PlayerRow>> WithoutRemovedAsync(
        List<PlayerRow> rows,
        Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
        CancellationToken ct
    )
    {
        var kept = new List<PlayerRow>(rows.Count);
        foreach (var r in rows)
        {
            if (!await privacy.IsOptedOutAsync(r.GovernorId, r.Uid, ct))
                kept.Add(r);
        }

        return kept;
    }

    private static void Collect(string kind, string json, List<PlayerRow> players, List<AllianceRow> alliances)
    {
        switch (kind)
        {
            case "player":
                AddPlayer(JsonSerializer.Deserialize<PlayerDto>(json, MightPulseJson.Options), players);
                break;
            case "players":
                foreach (var p in JsonSerializer.Deserialize<PlayersBatchDto>(json, MightPulseJson.Options)?.Players ?? [])
                    AddPlayer(p, players);
                break;
            case "alliance":
                var a = JsonSerializer.Deserialize<AllianceDto>(json, MightPulseJson.Options);
                if (a is null)
                    break;
                var kid = (int?)(a.Kid ?? a.Info?.Kid);
                var tag = a.Tag ?? a.Info?.Abbr;
                if (kid is { } k && !string.IsNullOrWhiteSpace(tag))
                {
                    alliances.Add(
                        new AllianceRow(k, tag, a.Aid ?? a.Info?.Aid, a.Info?.Name, a.Info?.Power, a.MemberCount ?? a.Info?.Count)
                    );
                    foreach (var m in a.Members ?? [])
                    {
                        if (m.GovernorId is { } gid && !string.IsNullOrWhiteSpace(m.NickName))
                            players.Add(new PlayerRow(gid, m.Uid, m.NickName!, (int?)(m.Kid ?? k), tag, m.Power, true, m.TownCenterLevel));
                    }
                }

                break;
            case "ranks":
                var r = JsonSerializer.Deserialize<RanksDto>(json, MightPulseJson.Options);
                foreach (var b in (r?.Boards ?? []).Append(r?.Board))
                    AddBoard(b, (int?)r?.Kid, players, alliances);
                break;
            case "kingdom":
                var kd = JsonSerializer.Deserialize<KingdomDetailDto>(json, MightPulseJson.Options);
                foreach (var b in kd?.Boards ?? [])
                    AddBoard(b, (int?)kd?.Kid, players, alliances);
                break;
        }
    }

    private static void AddPlayer(PlayerDto? p, List<PlayerRow> players)
    {
        var gid = p?.GovernorId ?? p?.Player?.GovernorId;
        if (p is null || gid is null || string.IsNullOrWhiteSpace(p.NickName))
            return;
        // A full player record is authoritative about the alliance, including having none.
        players.Add(new PlayerRow(gid.Value, p.Uid ?? p.Player?.Uid, p.NickName!, (int?)p.Kid, p.Alliance?.Abbr, p.Power, true, p.TownCenterLevel));
    }

    private static void AddBoard(RankBoardDto? board, int? kid, List<PlayerRow> players, List<AllianceRow> alliances)
    {
        if (board?.Rows is null)
            return;
        foreach (var row in board.Rows)
        {
            var rowKid = (int?)row.Kid ?? kid;
            if (board.Kind == "alliance" && rowKid is { } ak && !string.IsNullOrWhiteSpace(row.Abbr))
                alliances.Add(
                    new AllianceRow(ak, row.Abbr!, row.Aid, row.Name, board.Key == PowerBoardAlliances ? row.Score : null, row.MemberCount)
                );
            else if (board.Kind == "player" && row.GovernorId is { } gid && !string.IsNullOrWhiteSpace(row.NickName))
                players.Add(
                    new PlayerRow(
                        gid,
                        row.Uid,
                        row.NickName!,
                        rowKid,
                        row.AllianceAbbr,
                        board.Key == PowerBoardPlayers ? row.Score : null,
                        false
                    )
                );
        }
    }

    private async Task UpsertPlayersAsync(List<PlayerRow> rows, CancellationToken ct)
    {
        // The last row for a governor wins inside one copy. A full player record is authoritative about the alliance
        // (null means "in none"); a board row only adds a tag it shows and never clears a known one.
        // Ascending key order: workers indexing copies at the same time then lock shared rows in one order, which avoids deadlocks.
        var distinct = rows.GroupBy(r => r.GovernorId).Select(g => g.Last()).OrderBy(r => r.GovernorId).ToList();
        await UpsertPlayersAsync(distinct.Where(r => r.TagKnown).ToList(), "new.alliance_tag", ct);
        await UpsertPlayersAsync(distinct.Where(r => !r.TagKnown).ToList(), "COALESCE(new.alliance_tag, search_players.alliance_tag)", ct);
    }

    private async Task UpsertPlayersAsync(List<PlayerRow> rows, string tagUpdate, CancellationToken ct)
    {
        foreach (var chunk in rows.Chunk(200))
        {
            var sql = new StringBuilder(
                "INSERT INTO search_players (governor_id, uid, nick_name, kid, alliance_tag, power, tc_level, updated_utc) VALUES "
            );
            var args = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var r = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@g{i},@u{i},@n{i},@k{i},@t{i},@p{i},@c{i},@now)");
                args.Add($"g{i}", r.GovernorId);
                args.Add($"u{i}", r.Uid);
                args.Add($"n{i}", Cap(r.NickName, 100));
                args.Add($"k{i}", r.Kid);
                args.Add($"t{i}", string.IsNullOrWhiteSpace(r.Tag) ? null : Cap(r.Tag, 20));
                args.Add($"p{i}", r.Power);
                args.Add($"c{i}", r.Tc);
            }

            args.Add("now", time.GetUtcNow().UtcDateTime);
            sql.Append(
                " AS new ON DUPLICATE KEY UPDATE nick_name = new.nick_name, uid = COALESCE(new.uid, search_players.uid), "
                    + $"kid = COALESCE(new.kid, search_players.kid), alliance_tag = {tagUpdate}, "
                    + "power = COALESCE(new.power, search_players.power), tc_level = COALESCE(new.tc_level, search_players.tc_level), updated_utc = new.updated_utc"
            );
            await db.ExecuteAsync(sql.ToString(), args, ct);
        }
    }

    private async Task UpsertAlliancesAsync(List<AllianceRow> rows, CancellationToken ct)
    {
        var distinct = rows.GroupBy(r => (r.Kid, r.Tag))
            .Select(g => g.Last())
            .OrderBy(r => r.Kid)
            .ThenBy(r => r.Tag, StringComparer.Ordinal)
            .ToList();
        foreach (var chunk in distinct.Chunk(200))
        {
            var sql = new StringBuilder("INSERT INTO search_alliances (kid, tag, aid, name, power, member_count, updated_utc) VALUES ");
            var args = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var r = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@k{i},@t{i},@a{i},@n{i},@p{i},@m{i},@now)");
                args.Add($"k{i}", r.Kid);
                args.Add($"t{i}", Cap(r.Tag, 20));
                args.Add($"a{i}", r.Aid);
                args.Add($"n{i}", Cap(r.Name, 100));
                args.Add($"p{i}", r.Power);
                args.Add($"m{i}", r.Members);
            }

            args.Add("now", time.GetUtcNow().UtcDateTime);
            sql.Append(
                " AS new ON DUPLICATE KEY UPDATE aid = COALESCE(new.aid, search_alliances.aid), name = COALESCE(new.name, search_alliances.name), "
                    + "power = COALESCE(new.power, search_alliances.power), member_count = COALESCE(new.member_count, search_alliances.member_count), "
                    + "updated_utc = new.updated_utc"
            );
            await db.ExecuteAsync(sql.ToString(), args, ct);
        }
    }

    /// <summary>
    /// Players whose name contains <paramref name="q"/> (or whose governor id / uid is <paramref name="q"/>): exact name
    /// first, then names starting with it, then the rest, each by power.
    /// </summary>
    public Task<IReadOnlyList<PlayerHit>> SearchPlayersAsync(string q, int limit, CancellationToken ct = default) =>
        SearchPlayersAsync(q, limit, null, ct);

    /// <summary><see cref="SearchPlayersAsync(string, int, CancellationToken)"/> narrowed by <paramref name="filter"/> (kingdom, tag, power, TC).</summary>
    public async Task<IReadOnlyList<PlayerHit>> SearchPlayersAsync(string q, int limit, PlayerFilter? filter, CancellationToken ct = default)
    {
        q = q.Trim();
        if (q.Length == 0)
            return [];
        var phrase = FullTextPhrase(q);
        var args = TextArgs(q, phrase);
        args.Add("limit", limit);
        var where = PlayerWhere(filter, args);
        var sql = $"SELECT * FROM ({PlayerMatches(PlayerCols, phrase)}) hits {where} {PlayerOrder} LIMIT @limit";
        var rows = await db.QueryAsync<PlayerHitRow>(sql, args, readOnly: true, ct: ct);
        return rows.Select(ToHit).ToList();
    }

    /// <summary>
    /// One page of <see cref="SearchPlayersAsync(string, int, CancellationToken)"/>'s matches, in the same order. The whole result is capped at
    /// <paramref name="reachCap"/> rows, so <c>Total</c> is <c>min(matches, reachCap)</c> and no page reaches past it.
    /// </summary>
    public Task<Paged<PlayerHit>> SearchPlayersPagedAsync(string q, PageRequest request, int reachCap, CancellationToken ct = default) =>
        SearchPlayersPagedAsync(q, request, reachCap, null, ct);

    public async Task<Paged<PlayerHit>> SearchPlayersPagedAsync(string q, PageRequest request, int reachCap, PlayerFilter? filter, CancellationToken ct = default)
    {
        q = q.Trim();
        if (q.Length == 0)
            return Paged<PlayerHit>.Of([], 0, request);
        var phrase = FullTextPhrase(q);
        var cap = Math.Max(0, reachCap);
        var take = Math.Clamp(cap - request.Offset, 0, request.Size);
        var args = TextArgs(q, phrase);
        args.Add("reachCap", cap);
        args.Add("take", take);
        args.Add("offset", request.Offset);
        var where = PlayerWhere(filter, args);
        var countCols = where.Length == 0 ? "governor_id AS GovernorId" : PlayerCols;
        var total = await db.QuerySingleOrDefaultAsync<long>(
            $"SELECT COUNT(*) FROM (SELECT * FROM ({PlayerMatches(countCols, phrase)}) hits {where} LIMIT @reachCap) c",
            args,
            readOnly: true,
            ct: ct
        );
        IReadOnlyList<PlayerHit> items = [];
        if (take > 0)
        {
            var rows = await db.QueryAsync<PlayerHitRow>(
                $"SELECT * FROM ({PlayerMatches(PlayerCols, phrase)}) hits {where} {PlayerOrder} LIMIT @take OFFSET @offset",
                args,
                readOnly: true,
                ct: ct
            );
            items = rows.Select(ToHit).ToList();
        }

        return Paged<PlayerHit>.Of(items, total, request);
    }

    /// <summary>
    /// Players by filters alone, strongest first (<c>power DESC, governor_id</c>). The caller makes sure a kingdom or an alliance tag is among the
    /// filters, so the scan stays on an index (<c>ix_search_players_kid_power</c>, <c>ix_search_players_tag_power</c>).
    /// </summary>
    public async Task<Paged<PlayerHit>> FilterPlayersPagedAsync(PlayerFilter filter, PageRequest request, int reachCap, CancellationToken ct = default)
    {
        var cap = Math.Max(0, reachCap);
        var take = Math.Clamp(cap - request.Offset, 0, request.Size);
        var args = new DynamicParameters();
        args.Add("reachCap", cap);
        args.Add("take", take);
        args.Add("offset", request.Offset);
        var where = PlayerWhere(filter, args, "");
        var total = await db.QuerySingleOrDefaultAsync<long>(
            $"SELECT COUNT(*) FROM (SELECT 1 FROM search_players WHERE {VisiblePlayer}{where} LIMIT @reachCap) c",
            args,
            readOnly: true,
            ct: ct
        );
        IReadOnlyList<PlayerHit> items = [];
        if (take > 0)
        {
            var rows = await db.QueryAsync<PlayerHitRow>(
                $"SELECT {PlayerCols} FROM search_players WHERE {VisiblePlayer}{where} ORDER BY power DESC, governor_id LIMIT @take OFFSET @offset",
                args,
                readOnly: true,
                ct: ct
            );
            items = rows.Select(ToHit).ToList();
        }

        return Paged<PlayerHit>.Of(items, total, request);
    }

    /// <summary>
    /// How many players a search matches whose town-center level is not stored, ignoring the TC part of <paramref name="filter"/>: the number the page
    /// says are hidden while a TC filter is on. <paramref name="q"/> empty means a filter-only search.
    /// </summary>
    public async Task<int> CountPlayersWithoutTcAsync(string q, PlayerFilter filter, CancellationToken ct = default)
    {
        q = q.Trim();
        var args = q.Length == 0 ? new DynamicParameters() : TextArgs(q, FullTextPhrase(q));
        var rest = filter with { TcMin = null, TcMax = null };
        if (q.Length == 0)
        {
            var w = PlayerWhere(rest, args, "");
            return await db.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM (SELECT 1 FROM search_players WHERE tc_level IS NULL AND {VisiblePlayer}{w} LIMIT 100000) c", args, ct);
        }

        var where = PlayerWhere(rest, args);
        var phrase = FullTextPhrase(q);
        return await db.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM (SELECT * FROM ({PlayerMatches(PlayerCols, phrase)}) hits {(where.Length == 0 ? "WHERE" : where + " AND")} TcLevel IS NULL LIMIT 100000) c",
            args,
            ct
        );
    }

    /// <summary>One stored, visible player by governor id (an opted-out player is not returned), or null.</summary>
    public async Task<PlayerHit?> GetPlayerAsync(long governorId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<PlayerHitRow>(
            $"SELECT {PlayerCols} FROM search_players WHERE governor_id = @governorId AND {VisiblePlayer}",
            new { governorId },
            readOnly: true,
            ct: ct
        );
        return row is null ? null : ToHit(row);
    }

    /// <summary>One stored alliance by kingdom and tag (the tag is case-sensitive, as in the game), or null.</summary>
    public async Task<AllianceHit?> GetAllianceAsync(int kid, string tag, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<AllianceHitRow>(
            $"SELECT {AllianceCols} FROM search_alliances WHERE kid = @kid AND tag = @tag",
            new { kid, tag },
            readOnly: true,
            ct: ct
        );
        return row is null ? null : ToHit(row);
    }

    /// <summary>Alliances whose tag or name matches <paramref name="q"/>: exact tag first, then tag/name prefixes, then names containing it.</summary>
    public Task<IReadOnlyList<AllianceHit>> SearchAlliancesAsync(string q, int limit, CancellationToken ct = default) =>
        SearchAlliancesAsync(q, limit, null, ct);

    public async Task<IReadOnlyList<AllianceHit>> SearchAlliancesAsync(string q, int limit, AllianceFilter? filter, CancellationToken ct = default)
    {
        q = q.Trim();
        if (q.Length == 0)
            return [];
        var phrase = FullTextPhrase(q);
        var args = TextArgs(q, phrase);
        args.Add("limit", limit);
        var where = AllianceWhere(filter, args);
        var sql = $"SELECT * FROM ({AllianceMatches(AllianceCols, phrase)}) hits {where} {AllianceOrder} LIMIT @limit";
        var rows = await db.QueryAsync<AllianceHitRow>(sql, args, readOnly: true, ct: ct);
        return rows.Select(ToHit).ToList();
    }

    /// <summary>
    /// One page of <see cref="SearchAlliancesAsync(string, int, CancellationToken)"/>'s matches, in the same order, with the whole result capped at
    /// <paramref name="reachCap"/> rows (see <see cref="SearchPlayersPagedAsync(string, PageRequest, int, CancellationToken)"/>).
    /// </summary>
    public Task<Paged<AllianceHit>> SearchAlliancesPagedAsync(string q, PageRequest request, int reachCap, CancellationToken ct = default) =>
        SearchAlliancesPagedAsync(q, request, reachCap, null, ct);

    public async Task<Paged<AllianceHit>> SearchAlliancesPagedAsync(string q, PageRequest request, int reachCap, AllianceFilter? filter, CancellationToken ct = default)
    {
        q = q.Trim();
        if (q.Length == 0)
            return Paged<AllianceHit>.Of([], 0, request);
        var phrase = FullTextPhrase(q);
        var cap = Math.Max(0, reachCap);
        var take = Math.Clamp(cap - request.Offset, 0, request.Size);
        var args = TextArgs(q, phrase);
        args.Add("reachCap", cap);
        args.Add("take", take);
        args.Add("offset", request.Offset);
        var where = AllianceWhere(filter, args);
        var countCols = where.Length == 0 ? "kid AS Kid, tag AS Tag" : AllianceCols;
        var total = await db.QuerySingleOrDefaultAsync<long>(
            $"SELECT COUNT(*) FROM (SELECT * FROM ({AllianceMatches(countCols, phrase)}) hits {where} LIMIT @reachCap) c",
            args,
            readOnly: true,
            ct: ct
        );
        IReadOnlyList<AllianceHit> items = [];
        if (take > 0)
        {
            var rows = await db.QueryAsync<AllianceHitRow>(
                $"SELECT * FROM ({AllianceMatches(AllianceCols, phrase)}) hits {where} {AllianceOrder} LIMIT @take OFFSET @offset",
                args,
                readOnly: true,
                ct: ct
            );
            items = rows.Select(ToHit).ToList();
        }

        return Paged<AllianceHit>.Of(items, total, request);
    }

    private static DynamicParameters TextArgs(string q, string? phrase)
    {
        var args = new DynamicParameters();
        args.Add("id", QueryId(q));
        args.Add("q", q);
        args.Add("like", EscapeLike(q));
        args.Add("phrase", phrase);
        return args;
    }

    /// <summary>The filter's conditions on the aliased columns of a match set, as <c>WHERE ...</c> (empty when there is none), values as parameters.</summary>
    private static string PlayerWhere(PlayerFilter? f, DynamicParameters args, string lead = "WHERE")
    {
        if (f is null || f.IsEmpty)
            return "";
        var parts = new List<string>();
        var column = lead.Length == 0 ? (Func<string, string>)(c => c switch { "Kid" => "kid", "AllianceTag" => "alliance_tag", "Power" => "power", _ => "tc_level" }) : c => c;
        if (f.Kid is { } kid)
        {
            parts.Add($"{column("Kid")} = @fkid");
            args.Add("fkid", kid);
        }

        if (f.AllianceTag is { Length: > 0 } tag)
        {
            parts.Add($"{column("AllianceTag")} COLLATE utf8mb4_0900_ai_ci = @ftag");
            args.Add("ftag", tag);
        }

        if (f.PowerMin is { } pmin)
        {
            parts.Add($"{column("Power")} >= @fpmin");
            args.Add("fpmin", pmin);
        }

        if (f.PowerMax is { } pmax)
        {
            parts.Add($"{column("Power")} <= @fpmax");
            args.Add("fpmax", pmax);
        }

        if (f.TcMin is { } tmin)
        {
            parts.Add($"{column("TcLevel")} >= @ftmin");
            args.Add("ftmin", tmin);
        }

        if (f.TcMax is { } tmax)
        {
            parts.Add($"{column("TcLevel")} <= @ftmax");
            args.Add("ftmax", tmax);
        }

        return parts.Count == 0 ? "" : (lead.Length == 0 ? " AND " : lead + " ") + string.Join(" AND ", parts);
    }

    private static string AllianceWhere(AllianceFilter? f, DynamicParameters args)
    {
        if (f is null || f.IsEmpty)
            return "";
        var parts = new List<string>();
        if (f.Kid is { } kid)
        {
            parts.Add("Kid = @fkid");
            args.Add("fkid", kid);
        }

        if (f.PowerMin is { } pmin)
        {
            parts.Add("Power >= @fpmin");
            args.Add("fpmin", pmin);
        }

        if (f.PowerMax is { } pmax)
        {
            parts.Add("Power <= @fpmax");
            args.Add("fpmax", pmax);
        }

        return "WHERE " + string.Join(" AND ", parts);
    }

    private const string PlayerCols =
        "governor_id AS GovernorId, uid AS Uid, nick_name AS NickName, kid AS Kid, alliance_tag AS AllianceTag, power AS Power, updated_utc AS UpdatedUtc, tc_level AS TcLevel";

    // The ranking shared by the suggestions and the paged results, so the two cannot drift apart. Each ends on the
    // table's primary key, so ties (same relevance and power, or no power) keep one order across LIMIT/OFFSET pages.
    private const string PlayerOrder =
        "ORDER BY (GovernorId = @id OR Uid = @id) DESC, (NickName = @q) DESC, (NickName LIKE CONCAT(@like, '%')) DESC, Power IS NULL, Power DESC, GovernorId";

    private const string AllianceCols =
        "kid AS Kid, tag AS Tag, aid AS Aid, name AS Name, power AS Power, member_count AS MemberCount, updated_utc AS UpdatedUtc";

    private const string AllianceOrder =
        "ORDER BY (Tag COLLATE utf8mb4_0900_ai_ci = @q) DESC, (Tag COLLATE utf8mb4_0900_ai_ci LIKE CONCAT(@like, '%')) DESC, "
        + "(Name LIKE CONCAT(@like, '%')) DESC, Power IS NULL, Power DESC, Kid, Tag";

    // Check the database at read time so a concurrent re-index on another node cannot resurrect a removed player.
    private const string VisiblePlayer =
        "NOT EXISTS (SELECT 1 FROM player_removals r WHERE "
        + "TRIM(LEADING '0' FROM r.governor_id) = CAST(search_players.governor_id AS CHAR) "
        + "OR TRIM(LEADING '0' FROM r.uid) = CAST(search_players.uid AS CHAR))";

    /// <summary>The player rows matching <c>@id</c>, <c>@like</c> and (when there is one) <c>@phrase</c>, as a UNION that selects <paramref name="cols"/>.</summary>
    private static string PlayerMatches(string cols, string? phrase) =>
        $"""
            SELECT {cols} FROM search_players WHERE (governor_id = @id OR uid = @id) AND {VisiblePlayer}
            UNION SELECT {cols} FROM search_players WHERE nick_name LIKE CONCAT(@like, '%') AND {VisiblePlayer}
            {(
                phrase is null
                    ? ""
                    : $"UNION SELECT {cols} FROM search_players WHERE MATCH(nick_name) AGAINST(@phrase IN BOOLEAN MODE) AND {VisiblePlayer}"
            )}
            """;

    /// <summary>The alliance rows matching <c>@like</c> and (when there is one) <c>@phrase</c>, as a UNION that selects <paramref name="cols"/>.</summary>
    private static string AllianceMatches(string cols, string? phrase) =>
        $"""
            SELECT {cols} FROM search_alliances WHERE tag COLLATE utf8mb4_0900_ai_ci LIKE CONCAT(@like, '%')
            UNION SELECT {cols} FROM search_alliances WHERE name LIKE CONCAT(@like, '%')
            {(phrase is null ? "" : $"UNION SELECT {cols} FROM search_alliances WHERE MATCH(name) AGAINST(@phrase IN BOOLEAN MODE)")}
            """;

    private static long QueryId(string q) => long.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;

    private static PlayerHit ToHit(PlayerHitRow r) =>
        new(r.GovernorId, r.Uid, r.NickName, r.Kid, r.AllianceTag, r.Power, DateTime.SpecifyKind(r.UpdatedUtc, DateTimeKind.Utc), r.TcLevel);

    private static AllianceHit ToHit(AllianceHitRow r) =>
        new(r.Kid, r.Tag, r.Aid, r.Name, r.Power, r.MemberCount, DateTime.SpecifyKind(r.UpdatedUtc, DateTimeKind.Utc));

    /// <summary>Re-reads every stored copy into the index (after an upgrade, or from the admin page). Returns how many copies were read.</summary>
    public const int DefaultRebuildBatch = 200;

    public Task<int> RebuildAsync(StoredResourceStore store, CancellationToken ct = default) =>
        RebuildAsync(store, DefaultRebuildBatch, null, ct);

    /// <summary>
    /// Re-reads every stored copy into the index, <paramref name="batchSize"/> copies at a time in key order (keyset
    /// paging, so memory stays flat however many copies there are). <paramref name="progress"/> gets the running total
    /// after each batch. Returns how many copies were read.
    /// </summary>
    public async Task<int> RebuildAsync(
        StoredResourceStore store,
        int batchSize,
        Func<int, CancellationToken, Task>? progress,
        CancellationToken ct = default
    )
    {
        string? after = null;
        var count = 0;
        while (true)
        {
            var page = await store.PageAsync(after, batchSize, ct);
            if (page.Count == 0)
                return count;
            foreach (var copy in page)
                await IndexAsync(copy, ct);
            count += page.Count;
            after = page[^1].Key;
            if (progress is not null)
                await progress(count, ct);
        }
    }

    /// <summary>The kind of a stored copy's key (the part before the first ':'): copies of one kind are indexed side by side, kinds one after another.</summary>
    private static string KeyGroup(string key)
    {
        var i = key.IndexOf(':');
        return i < 0 ? key : key[..i];
    }

    /// <summary>How a parallel rebuild ended: how many copies were indexed, and whether it was stopped before reading them all.</summary>
    public sealed record RebuildResult(int Read, bool Stopped);

    /// <summary>
    /// <see cref="RebuildAsync(StoredResourceStore, int, Func{int, CancellationToken, Task}?, CancellationToken)"/> with
    /// <paramref name="workers"/> indexing at once: one reader pages the stored copies in key order into a bounded channel and
    /// the workers take copies from it. Copies of different kinds can hold the same player (an <c>alliance:</c> roster and a
    /// <c>player:</c> record), and the later kind in key order must win as it does in a one-at-a-time rebuild, so the
    /// reader waits for every worker to finish one kind (the key's prefix before the first ':') before it hands out the
    /// next; only copies of the same kind are indexed in parallel.
    /// <paramref name="progress"/> gets the running total about every <paramref name="batchSize"/> copies and once at the end
    /// (the totals can arrive out of order, so a writer should keep the largest). <paramref name="stop"/> is asked at most once
    /// a second; when it says yes the reader and the workers end after the copy each is indexing, and the result says
    /// <see cref="RebuildResult.Stopped"/>.
    /// </summary>
    public async Task<RebuildResult> RebuildAsync(
        StoredResourceStore store,
        int batchSize,
        int workers,
        Func<int, CancellationToken, Task>? progress,
        Func<CancellationToken, Task<bool>>? stop,
        CancellationToken ct = default
    )
    {
        batchSize = Math.Max(1, batchSize);
        workers = Math.Max(1, workers);
        var channel = Channel.CreateBounded<StoredCopy>(
            new BoundedChannelOptions(batchSize * 2) { SingleWriter = true, SingleReader = workers == 1 }
        );
        // Cancelled when a stop is seen or a task fails, to free a reader waiting for room and workers waiting for copies.
        // Copies already being indexed use ct, so they finish.
        using var halt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var count = 0;
        var stopped = 0;
        var lastCheck = Environment.TickCount64;
        ExceptionDispatchInfo? failure = null;
        var inFlight = 0; // copies handed to the channel and not yet indexed: the precedence barrier waits for zero

        async Task<bool> StopRequestedAsync()
        {
            if (Volatile.Read(ref stopped) == 1)
                return true;
            if (stop is null)
                return false;
            var now = Environment.TickCount64;
            var last = Volatile.Read(ref lastCheck);
            if (now - last < 1000 || Interlocked.CompareExchange(ref lastCheck, now, last) != last)
                return false;
            if (!await stop(ct))
                return false;
            Volatile.Write(ref stopped, 1);
            await halt.CancelAsync();
            return true;
        }

        void Fail(Exception ex)
        {
            Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(ex), null);
            halt.Cancel();
        }

        async Task ReadAsync()
        {
            try
            {
                string? after = null;
                string? group = null;
                while (!await StopRequestedAsync())
                {
                    var page = await store.PageAsync(after, batchSize, ct);
                    if (page.Count == 0)
                        break;
                    foreach (var copy in page)
                    {
                        // Barrier: a group's copies are indexed only after every copy of the group before it is done.
                        var g = KeyGroup(copy.Key);
                        if (group is not null && g != group)
                        {
                            while (Volatile.Read(ref inFlight) > 0)
                                await Task.Delay(5, halt.Token);
                        }

                        group = g;
                        Interlocked.Increment(ref inFlight);
                        await channel.Writer.WriteAsync(copy, halt.Token);
                    }

                    after = page[^1].Key;
                }

                channel.Writer.TryComplete();
            }
            catch (OperationCanceledException) when (halt.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                channel.Writer.TryComplete(); // stopped, or another task failed (its error is rethrown below)
            }
            catch (Exception ex)
            {
                Fail(ex);
                channel.Writer.TryComplete();
            }
        }

        async Task WorkAsync()
        {
            try
            {
                await foreach (var copy in channel.Reader.ReadAllAsync(halt.Token))
                {
                    if (await StopRequestedAsync())
                        return;
                    try
                    {
                        await IndexAsync(copy, ct);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref inFlight);
                    }

                    var n = Interlocked.Increment(ref count);
                    if (progress is not null && n % batchSize == 0)
                        await progress(n, ct);
                }
            }
            catch (OperationCanceledException) when (halt.IsCancellationRequested && !ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        var tasks = new List<Task> { Task.Run(ReadAsync, CancellationToken.None) };
        for (var i = 0; i < workers; i++)
            tasks.Add(Task.Run(WorkAsync, CancellationToken.None));
        await Task.WhenAll(tasks);

        ct.ThrowIfCancellationRequested();
        failure?.Throw();
        var read = Volatile.Read(ref count);
        if (progress is not null)
            await progress(read, ct);
        return new RebuildResult(read, Volatile.Read(ref stopped) == 1);
    }

    public async Task<(long Players, long Alliances)> CountsAsync(CancellationToken ct = default) =>
        (
            await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM search_players", ct: ct),
            await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM search_alliances", ct: ct)
        );

    /// <summary>A boolean-mode phrase for the ngram index, or null when the text is shorter than one ngram token (2).</summary>
    private static string? FullTextPhrase(string q)
    {
        var clean = new string(
            q.Where(c => c is not ('"' or '+' or '-' or '<' or '>' or '(' or ')' or '~' or '*' or '@')).ToArray()
        ).Trim();
        return clean.Length < 2 ? null : $"\"{clean}\"";
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];

    private sealed class PlayerHitRow
    {
        public long GovernorId { get; set; }
        public long? Uid { get; set; }
        public string NickName { get; set; } = "";
        public int? Kid { get; set; }
        public string? AllianceTag { get; set; }
        public long? Power { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public int? TcLevel { get; set; }
    }

    private sealed class AllianceHitRow
    {
        public int Kid { get; set; }
        public string Tag { get; set; } = "";
        public long? Aid { get; set; }
        public string? Name { get; set; }
        public long? Power { get; set; }
        public int? MemberCount { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }
}
