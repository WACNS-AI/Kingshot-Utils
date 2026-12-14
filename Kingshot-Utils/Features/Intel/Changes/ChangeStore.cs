using System.Globalization;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// A keyset position <c>(recorded_utc, id, day)</c> on a snapshot table; <c>Id</c> is the uid or aid. <see cref="CaughtUp"/> says the run that saved it read
/// everything written up to that point: only then does the next run step back by <c>changes.overlap_minutes</c>. A run that stopped at its chunk limit
/// resumes exactly where it stopped, so a back-fill (all rows share the migration time) always moves forward instead of re-reading the same rows.
/// </summary>
public readonly record struct Watermark(DateTime RecordedUtc, long Id, DateOnly Day, bool CaughtUp = false)
{
    public static Watermark Start { get; } = new(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc), 0, new DateOnly(1, 1, 1));

    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.ffffff";

    public string Serialize() =>
        string.Create(CultureInfo.InvariantCulture, $"{RecordedUtc.ToString(Format, CultureInfo.InvariantCulture)}|{Id}|{Day:yyyy-MM-dd}|{(CaughtUp ? 1 : 0)}");

    public static Watermark? Parse(string? text)
    {
        var parts = text?.Split('|');
        if (
            parts is not { Length: 3 or 4 }
            || !DateTime.TryParseExact(parts[0], Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !DateOnly.TryParseExact(parts[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        )
            return null;
        return new Watermark(at, id, day, parts.Length == 4 && parts[3] == "1");
    }
}

/// <summary>A complete roster written since the watermark, with the alliance's kingdom on that day when a snapshot exists.</summary>
public sealed class RosterWrite
{
    public long Aid { get; set; }
    public DateTime Day { get; set; }
    public DateTime RecordedUtc { get; set; }
    public int? Kid { get; set; }
}

/// <summary>A stored change event as read back.</summary>
public sealed class ChangeEventRow
{
    public long Id { get; set; }
    public string EntityKind { get; set; } = "";
    public long EntityId { get; set; }
    public long SubjectUid { get; set; }
    public string Kind { get; set; } = "";
    public DateTime Day { get; set; }
    public string? ValueFrom { get; set; }
    public string? ValueTo { get; set; }
    public long? Delta { get; set; }
    public decimal? Pct { get; set; }
    public int Severity { get; set; }
    public int? Kid { get; set; }
}

/// <summary>All SQL of change detection and of reading the feed. Detection reads only the rows written since the watermark; nothing here scans a snapshot table.</summary>
public sealed class ChangeStore(IMySqlDb db)
{
    public const string PlayerMark = "changes.player.watermark";
    public const string AllianceMark = "changes.alliance.watermark";
    public const string RosterMark = "changes.roster.watermark";
    public const string CaughtUpName = "changes.caught_up_utc";

    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    // ---- watermarks ----------------------------------------------------------------------------------------------------

    public async Task<Watermark?> WatermarkAsync(string name, CancellationToken ct) =>
        Watermark.Parse(await db.QuerySingleOrDefaultAsync<string>("SELECT value FROM crawl_state WHERE name = @name", new { name }, ct: ct));

    public Task SetWatermarkAsync(string name, Watermark mark, DateTimeOffset now, CancellationToken ct) => SetStateAsync(name, mark.Serialize(), now, ct);

    private Task SetStateAsync(string name, string value, DateTimeOffset now, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO crawl_state (name, value, updated_utc) VALUES (@name, @value, @now) AS new "
                + "ON DUPLICATE KEY UPDATE value = new.value, updated_utc = new.updated_utc",
            new
            {
                name,
                value,
                now = now.UtcDateTime,
            },
            ct
        );

    /// <summary>The time of the last tick that read up to the newest written row: "Changes up to {time}" on Admin &gt; History.</summary>
    public Task SetCaughtUpAsync(DateTimeOffset now, CancellationToken ct) =>
        SetStateAsync(CaughtUpName, now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), now, ct);

    public async Task<DateTime?> CaughtUpAsync(CancellationToken ct)
    {
        var value = await db.QuerySingleOrDefaultAsync<string>("SELECT value FROM crawl_state WHERE name = @name", new { name = CaughtUpName }, ct: ct);
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : null;
    }

    // ---- keyset reads --------------------------------------------------------------------------------------------------

    /// <summary>
    /// The next chunk of player rows after <paramref name="after"/> on <c>ix_player_snapshots_recorded</c>, each with its previous row (at most
    /// <paramref name="maxGapDays"/> earlier) found by one primary-key probe. Never scans the table and uses no window function over it.
    /// </summary>
    public async Task<IReadOnlyList<PlayerPair>> PlayerChunkAsync(Watermark after, int take, int maxGapDays, CancellationToken ct) =>
        await db.QueryAsync<PlayerPair>(
            """
            SELECT cur.uid AS Uid, cur.day AS Day, cur.governor_id AS GovernorId, cur.nick_name AS Name, cur.kid AS Kid,
                   cur.alliance_aid AS AllianceAid, cur.alliance_tag AS AllianceTag, cur.power AS Power, cur.kills AS Kills,
                   cur.tc_level AS TcLevel, cur.loc_hash AS LocHash, cur.recorded_utc AS RecordedUtc,
                   prev.day AS PrevDay, prev.nick_name AS PrevName, prev.kid AS PrevKid, prev.alliance_aid AS PrevAllianceAid,
                   prev.alliance_tag AS PrevAllianceTag, prev.power AS PrevPower, prev.kills AS PrevKills,
                   prev.tc_level AS PrevTcLevel, prev.loc_hash AS PrevLocHash
            FROM (SELECT * FROM player_snapshots
                  WHERE (recorded_utc, uid, day) > (@ts, @id, @day)
                  ORDER BY recorded_utc, uid, day LIMIT @take) cur
            LEFT JOIN LATERAL (SELECT p.* FROM player_snapshots p
                  WHERE p.uid = cur.uid AND p.day < cur.day AND p.day >= DATE_SUB(cur.day, INTERVAL @maxGap DAY)
                  ORDER BY p.day DESC LIMIT 1) prev ON TRUE
            ORDER BY cur.recorded_utc, cur.uid, cur.day
            """,
            new
            {
                ts = after.RecordedUtc,
                id = after.Id,
                day = At(after.Day),
                take,
                maxGap = maxGapDays,
            },
            ct: ct
        );

    public async Task<IReadOnlyList<AlliancePair>> AllianceChunkAsync(Watermark after, int take, int maxGapDays, CancellationToken ct) =>
        await db.QueryAsync<AlliancePair>(
            """
            SELECT cur.aid AS Aid, cur.day AS Day, cur.kid AS Kid, cur.tag AS Tag, cur.name AS Name, cur.power AS Power, cur.recorded_utc AS RecordedUtc,
                   prev.day AS PrevDay, prev.tag AS PrevTag, prev.name AS PrevName, prev.power AS PrevPower
            FROM (SELECT * FROM alliance_snapshots
                  WHERE (recorded_utc, aid, day) > (@ts, @id, @day)
                  ORDER BY recorded_utc, aid, day LIMIT @take) cur
            LEFT JOIN LATERAL (SELECT p.* FROM alliance_snapshots p
                  WHERE p.aid = cur.aid AND p.day < cur.day AND p.day >= DATE_SUB(cur.day, INTERVAL @maxGap DAY)
                  ORDER BY p.day DESC LIMIT 1) prev ON TRUE
            ORDER BY cur.recorded_utc, cur.aid, cur.day
            """,
            new
            {
                ts = after.RecordedUtc,
                id = after.Id,
                day = At(after.Day),
                take,
                maxGap = maxGapDays,
            },
            ct: ct
        );

    public async Task<IReadOnlyList<RosterWrite>> RosterChunkAsync(Watermark after, int take, CancellationToken ct) =>
        await db.QueryAsync<RosterWrite>(
            """
            SELECT c.aid AS Aid, c.day AS Day, c.recorded_utc AS RecordedUtc,
                   (SELECT s.kid FROM alliance_snapshots s WHERE s.aid = c.aid AND s.day = c.day) AS Kid
            FROM (SELECT * FROM alliance_roster_complete
                  WHERE (recorded_utc, aid, day) > (@ts, @id, @day)
                  ORDER BY recorded_utc, aid, day LIMIT @take) c
            ORDER BY c.recorded_utc, c.aid, c.day
            """,
            new
            {
                ts = after.RecordedUtc,
                id = after.Id,
                day = At(after.Day),
                take,
            },
            ct: ct
        );

    private const string PlayerPairColumns =
        """
        s.uid AS Uid, s.day AS Day, s.governor_id AS GovernorId, s.nick_name AS Name, s.kid AS Kid,
        s.alliance_aid AS AllianceAid, s.alliance_tag AS AllianceTag, s.power AS Power, s.kills AS Kills,
        s.tc_level AS TcLevel, s.loc_hash AS LocHash, s.recorded_utc AS RecordedUtc,
        c.day AS PrevDay, c.nick_name AS PrevName, c.kid AS PrevKid, c.alliance_aid AS PrevAllianceAid,
        c.alliance_tag AS PrevAllianceTag, c.power AS PrevPower, c.kills AS PrevKills,
        c.tc_level AS PrevTcLevel, c.loc_hash AS PrevLocHash
        """;

    /// <summary>
    /// The immediate next row (at most <paramref name="maxGapDays"/> later) of each row in <paramref name="rows"/>, paired with that row as its baseline. A snapshot
    /// that arrives or is corrected late changes what the next day is compared with, and the next day's own write time did not move.
    /// </summary>
    public async Task<IReadOnlyList<PlayerPair>> PlayerSuccessorsAsync(IReadOnlyList<PlayerPair> rows, int maxGapDays, CancellationToken ct)
    {
        var result = new List<PlayerPair>();
        foreach (var chunk in rows.Chunk(500))
        {
            var args = new Dapper.DynamicParameters();
            var keys = new System.Text.StringBuilder();
            for (var i = 0; i < chunk.Length; i++)
            {
                keys.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"(@u{i},@d{i})");
                args.Add($"u{i}", chunk[i].Uid);
                args.Add($"d{i}", chunk[i].Day);
            }

            args.Add("maxGap", maxGapDays);
            result.AddRange(
                await db.QueryAsync<PlayerPair>(
                    $"SELECT {PlayerPairColumns} FROM player_snapshots c "
                        + "JOIN LATERAL (SELECT n.* FROM player_snapshots n WHERE n.uid = c.uid AND n.day > c.day AND n.day <= DATE_ADD(c.day, INTERVAL @maxGap DAY) ORDER BY n.day LIMIT 1) s ON TRUE "
                        + $"WHERE (c.uid, c.day) IN ({keys})",
                    args,
                    ct: ct
                )
            );
        }

        return result;
    }

    public async Task<IReadOnlyList<AlliancePair>> AllianceSuccessorsAsync(IReadOnlyList<AlliancePair> rows, int maxGapDays, CancellationToken ct)
    {
        var result = new List<AlliancePair>();
        foreach (var chunk in rows.Chunk(500))
        {
            var args = new Dapper.DynamicParameters();
            var keys = new System.Text.StringBuilder();
            for (var i = 0; i < chunk.Length; i++)
            {
                keys.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"(@a{i},@d{i})");
                args.Add($"a{i}", chunk[i].Aid);
                args.Add($"d{i}", chunk[i].Day);
            }

            args.Add("maxGap", maxGapDays);
            result.AddRange(
                await db.QueryAsync<AlliancePair>(
                    "SELECT s.aid AS Aid, s.day AS Day, s.kid AS Kid, s.tag AS Tag, s.name AS Name, s.power AS Power, s.recorded_utc AS RecordedUtc, "
                        + "c.day AS PrevDay, c.tag AS PrevTag, c.name AS PrevName, c.power AS PrevPower FROM alliance_snapshots c "
                        + "JOIN LATERAL (SELECT n.* FROM alliance_snapshots n WHERE n.aid = c.aid AND n.day > c.day AND n.day <= DATE_ADD(c.day, INTERVAL @maxGap DAY) ORDER BY n.day LIMIT 1) s ON TRUE "
                        + $"WHERE (c.aid, c.day) IN ({keys})",
                    args,
                    ct: ct
                )
            );
        }

        return result;
    }

    /// <summary>The next complete roster of the alliance after <paramref name="day"/>, no further on than <paramref name="maxGapDays"/>.</summary>
    public async Task<RosterWrite?> NextRosterAsync(long aid, DateOnly day, int maxGapDays, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync<RosterWrite>(
            """
            SELECT c.aid AS Aid, c.day AS Day, c.recorded_utc AS RecordedUtc,
                   (SELECT s.kid FROM alliance_snapshots s WHERE s.aid = c.aid AND s.day = c.day) AS Kid
            FROM alliance_roster_complete c
            WHERE c.aid = @aid AND c.day > @day AND c.day <= DATE_ADD(@day, INTERVAL @gap DAY) ORDER BY c.day LIMIT 1
            """,
            new
            {
                aid,
                day = At(day),
                gap = maxGapDays,
            },
            ct: ct
        );

    /// <summary>The newest complete roster of the alliance before <paramref name="day"/>, no further back than <paramref name="maxGapDays"/>.</summary>
    public async Task<DateOnly?> PreviousRosterDayAsync(long aid, DateOnly day, int maxGapDays, CancellationToken ct)
    {
        var found = await db.ExecuteScalarAsync<DateTime?>(
            "SELECT day FROM alliance_roster_complete WHERE aid = @aid AND day < @day AND day >= DATE_SUB(@day, INTERVAL @gap DAY) ORDER BY day DESC LIMIT 1",
            new
            {
                aid,
                day = At(day),
                gap = maxGapDays,
            },
            ct
        );
        return found is { } d ? DateOnly.FromDateTime(d) : null;
    }

    public async Task<IReadOnlySet<long>> RosterMembersAsync(long aid, DateOnly day, CancellationToken ct) =>
        (await db.QueryAsync<long>("SELECT uid FROM alliance_roster_days WHERE aid = @aid AND day = @day", new { aid, day = At(day) }, ct: ct)).ToHashSet();

    private sealed class RankRow
    {
        public long Uid { get; set; }
        public int Rank { get; set; }
    }

    /// <summary>The stored alliance rank of each member of the alliance on a day (uses <c>ix_player_snapshots_alliance</c>).</summary>
    public async Task<IReadOnlyDictionary<long, int>> RanksAsync(long aid, DateOnly day, CancellationToken ct) =>
        (
            await db.QueryAsync<RankRow>(
                "SELECT uid AS Uid, CAST(alliance_rank AS SIGNED) AS `Rank` FROM player_snapshots WHERE alliance_aid = @aid AND day = @day AND alliance_rank IS NOT NULL",
                new { aid, day = At(day) },
                ct: ct
            )
        ).ToDictionary(r => r.Uid, r => r.Rank);

    private sealed class LatestTag
    {
        public long Uid { get; set; }
        public long? Aid { get; set; }
        public string? Tag { get; set; }
    }

    /// <summary>For members who left the alliance: the tag of the alliance their newest stored row (on or after <paramref name="from"/>) shows, when it is another one.</summary>
    public async Task<IReadOnlyDictionary<long, string?>> LeftForAsync(IReadOnlyCollection<long> uids, long aid, DateOnly from, CancellationToken ct)
    {
        var result = new Dictionary<long, string?>();
        foreach (var chunk in uids.Chunk(500))
        {
            var rows = await db.QueryAsync<LatestTag>(
                """
                SELECT x.uid AS Uid, x.alliance_aid AS Aid, x.alliance_tag AS Tag
                FROM (SELECT uid, alliance_aid, alliance_tag, ROW_NUMBER() OVER (PARTITION BY uid ORDER BY day DESC) AS rn
                      FROM player_snapshots WHERE uid IN @uids AND day >= @from) x WHERE x.rn = 1
                """,
                new { uids = chunk, from = At(from) },
                ct: ct
            );
            foreach (var r in rows)
                result[r.Uid] = r.Aid is { } a && a != aid ? r.Tag : null;
        }

        return result;
    }

    // ---- writing events -------------------------------------------------------------------------------------------------

    private sealed class KeyRow
    {
        public long Id { get; set; }
        public string EntityKind { get; set; } = "";
        public long EntityId { get; set; }
        public long SubjectUid { get; set; }
        public string Kind { get; set; } = "";
        public DateTime Day { get; set; }
    }

    private static (string, long, string, DateOnly, long) KeyOf(NewChange c) => (c.EntityKind, c.EntityId, c.Kind, c.Day, c.SubjectUid);

    /// <summary>
    /// Writes the events: a new one is inserted, one that already exists (same entity, kind, day and subject) is rewritten with the newest payload and keeps
    /// its id and <c>detected_utc</c>, so a snapshot corrected later the same day never duplicates it and never alerts twice. Returns the rows that are new.
    /// </summary>
    public async Task<IReadOnlyList<(long Id, NewChange Change)>> UpsertAsync(IReadOnlyList<NewChange> changes, DateTime nowUtc, CancellationToken ct)
    {
        var fresh = new List<(long, NewChange)>();
        var distinct = changes.GroupBy(KeyOf).Select(g => g.Last()).ToList();
        foreach (var chunk in distinct.Chunk(400))
        {
            var existing = await KeysAsync(chunk, ct);
            var sql = new System.Text.StringBuilder(
                "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, prev_day, kid, severity, value_from, value_to, delta, pct, detected_utc) VALUES "
            );
            var args = new Dapper.DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var c = chunk[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(CultureInfo.InvariantCulture, $"(@k{i},@e{i},@s{i},@n{i},@d{i},@pd{i},@kid{i},@sev{i},@f{i},@t{i},@dl{i},@pc{i},@now)");
                args.Add($"k{i}", c.EntityKind);
                args.Add($"e{i}", c.EntityId);
                args.Add($"s{i}", c.SubjectUid);
                args.Add($"n{i}", c.Kind);
                args.Add($"d{i}", At(c.Day));
                args.Add($"pd{i}", c.PrevDay is { } p ? At(p) : (DateTime?)null);
                args.Add($"kid{i}", c.Kid);
                args.Add($"sev{i}", c.Severity);
                args.Add($"f{i}", c.From);
                args.Add($"t{i}", c.To);
                args.Add($"dl{i}", c.Delta);
                args.Add($"pc{i}", c.Pct);
            }

            args.Add("now", nowUtc);
            sql.Append(
                " AS new ON DUPLICATE KEY UPDATE prev_day = new.prev_day, kid = new.kid, severity = new.severity, "
                    + "value_from = new.value_from, value_to = new.value_to, delta = new.delta, pct = new.pct"
            );
            await db.ExecuteAsync(sql.ToString(), args, ct);

            var after = await KeysAsync(chunk, ct);
            foreach (var c in chunk)
            {
                var key = KeyOf(c);
                if (!existing.ContainsKey(key) && after.TryGetValue(key, out var id))
                    fresh.Add((id, c));
            }
        }

        return fresh;
    }

    private async Task<Dictionary<(string, long, string, DateOnly, long), long>> KeysAsync(IReadOnlyList<NewChange> chunk, CancellationToken ct)
    {
        var map = new Dictionary<(string, long, string, DateOnly, long), long>();
        foreach (var group in chunk.GroupBy(c => c.EntityKind))
        {
            var ids = group.Select(c => c.EntityId).Distinct().ToArray();
            var rows = await db.QueryAsync<KeyRow>(
                "SELECT id AS Id, entity_kind AS EntityKind, entity_id AS EntityId, subject_uid AS SubjectUid, kind AS Kind, day AS Day FROM change_events "
                    + "WHERE entity_kind = @kind AND entity_id IN @ids AND day >= @minDay AND day <= @maxDay",
                new
                {
                    kind = group.Key,
                    ids,
                    minDay = At(group.Min(c => c.Day)),
                    maxDay = At(group.Max(c => c.Day)),
                },
                ct: ct
            );
            foreach (var r in rows)
                map[(r.EntityKind, r.EntityId, r.Kind, DateOnly.FromDateTime(r.Day), r.SubjectUid)] = r.Id;
        }

        return map;
    }

    /// <summary>
    /// Removes the stored events that a re-judged entity-day no longer produces: for every <paramref name="scopes"/> entry (entity id, day), an event of one of
    /// <paramref name="kinds"/> that is not in <paramref name="keep"/> is deleted. A snapshot corrected so that a change disappears (or turns into the other
    /// direction) must not leave the old event in the feed.
    /// </summary>
    public async Task<int> ReconcileAsync(
        string entityKind,
        IReadOnlyCollection<(long EntityId, DateOnly Day)> scopes,
        IReadOnlySet<string> kinds,
        IReadOnlyCollection<NewChange> keep,
        CancellationToken ct
    )
    {
        if (scopes.Count == 0)
            return 0;
        var scopeSet = scopes.ToHashSet();
        var keepSet = keep.Where(c => c.EntityKind == entityKind).Select(c => (c.EntityId, c.Day, c.Kind, c.SubjectUid)).ToHashSet();
        var stale = new List<long>();
        foreach (var chunk in scopes.Select(s => s.EntityId).Distinct().Chunk(500))
        {
            var days = scopes.Where(s => chunk.Contains(s.EntityId)).Select(s => s.Day).ToList();
            var rows = await db.QueryAsync<KeyRow>(
                "SELECT id AS Id, entity_kind AS EntityKind, entity_id AS EntityId, subject_uid AS SubjectUid, kind AS Kind, day AS Day FROM change_events "
                    + "WHERE entity_kind = @entityKind AND entity_id IN @ids AND day >= @minDay AND day <= @maxDay AND kind IN @kinds",
                new
                {
                    entityKind,
                    ids = chunk,
                    minDay = At(days.Min()),
                    maxDay = At(days.Max()),
                    kinds = kinds.ToArray(),
                },
                ct: ct
            );
            foreach (var r in rows)
            {
                var day = DateOnly.FromDateTime(r.Day);
                if (scopeSet.Contains((r.EntityId, day)) && !keepSet.Contains((r.EntityId, day, r.Kind, r.SubjectUid)))
                    stale.Add(r.Id);
            }
        }

        var deleted = 0;
        foreach (var chunk in stale.Chunk(500))
            deleted += await db.ExecuteAsync("DELETE FROM change_events WHERE id IN @ids", new { ids = chunk }, ct);
        return deleted;
    }

    // ---- housekeeping ---------------------------------------------------------------------------------------------------

    /// <summary>Deletes events older than <paramref name="before"/> in batches of <paramref name="batch"/> (on <c>ix_change_events_day</c>), so a large first prune holds no long lock.</summary>
    public async Task<int> PruneAsync(DateOnly before, int batch, CancellationToken ct)
    {
        var total = 0;
        int deleted;
        do
        {
            ct.ThrowIfCancellationRequested();
            deleted = await db.ExecuteAsync("DELETE FROM change_events WHERE day < @before ORDER BY day LIMIT @batch", new { before = At(before), batch }, ct);
            total += deleted;
        } while (deleted >= batch);

        return total;
    }

    /// <summary>Removes every event about a player (as the entity or as the subject of an alliance event). Used when the player opts out.</summary>
    public Task<int> DeleteForPlayerAsync(long uid, CancellationToken ct) =>
        db.ExecuteAsync("DELETE FROM change_events WHERE (entity_kind = 'player' AND entity_id = @uid) OR subject_uid = @uid", new { uid }, ct);

    public Task<long> CountAsync(CancellationToken ct) =>
        db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM change_events", null, ct);

    // ---- feed reads -----------------------------------------------------------------------------------------------------

    private const string Columns =
        "id AS Id, entity_kind AS EntityKind, entity_id AS EntityId, subject_uid AS SubjectUid, kind AS Kind, day AS Day, value_from AS ValueFrom, "
        + "value_to AS ValueTo, delta AS Delta, pct AS Pct, CAST(severity AS SIGNED) AS Severity, kid AS Kid";

    public async Task<IReadOnlyList<ChangeEventRow>> ForPlayerAsync(long uid, long? beforeId, int take, CancellationToken ct) =>
        await db.QueryAsync<ChangeEventRow>(
            $"SELECT {Columns} FROM change_events WHERE entity_kind = 'player' AND entity_id = @uid AND (@before IS NULL OR id < @before) ORDER BY id DESC LIMIT @take",
            new
            {
                uid,
                before = beforeId,
                take,
            },
            readOnly: true,
            ct: ct
        );

    public async Task<IReadOnlyList<ChangeEventRow>> ForAllianceAsync(long aid, long? beforeId, int take, ChangeFilter filter, DateOnly? from, CancellationToken ct) =>
        await db.QueryAsync<ChangeEventRow>(
            $"SELECT {Columns} FROM change_events WHERE entity_kind = 'alliance' AND entity_id = @aid AND (@before IS NULL OR id < @before) "
                + "AND (@from IS NULL OR day >= @from) AND (@subject IS NULL OR subject_uid = @subject) "
                + (filter.Kinds is { Count: > 0 } ? "AND kind IN @kinds " : "")
                + "ORDER BY id DESC LIMIT @take",
            new
            {
                aid,
                before = beforeId,
                take,
                from = from is { } f ? At(f) : (DateTime?)null,
                subject = filter.SubjectUid,
                kinds = filter.Kinds?.ToArray(),
            },
            readOnly: true,
            ct: ct
        );

    public async Task<IReadOnlyList<ChangeEventRow>> MarkersAsync(string entityKind, long entityId, DateOnly from, CancellationToken ct) =>
        await db.QueryAsync<ChangeEventRow>(
            $"SELECT {Columns} FROM change_events WHERE entity_kind = @entityKind AND entity_id = @entityId AND day >= @from ORDER BY id DESC LIMIT 2000",
            new
            {
                entityKind,
                entityId,
                from = At(from),
            },
            readOnly: true,
            ct: ct
        );

    public Task<ChangeEventRow?> ByIdAsync(long id, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<ChangeEventRow>($"SELECT {Columns} FROM change_events WHERE id = @id", new { id }, ct: ct);

    /// <summary>Several events in one query (the ones that still exist), for callers that would otherwise read them one by one.</summary>
    public async Task<IReadOnlyList<ChangeEventRow>> ByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        ids.Count == 0
            ? []
            : (await db.QueryAsync<ChangeEventRow>($"SELECT {Columns} FROM change_events WHERE id IN @ids", new { ids = ids.ToArray() }, readOnly: true, ct: ct)).ToList();
}
