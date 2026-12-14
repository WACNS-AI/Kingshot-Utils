using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// The <c>user_targets</c>, <c>user_target_groups</c> and <c>target_alerts</c> tables: all SQL of My targets. Every read and write of a user's own rows takes the
/// user id, so one user can never touch another's. Never reads the removal list; callers filter through <c>IPlayerPrivacy</c>.
/// </summary>
public sealed class TargetStore(IMySqlDb db, TimeProvider time)
{
    private const string Columns =
        "t.id AS Id, t.user_id AS UserId, t.kind AS Kind, t.target_key AS TargetKey, t.governor_id AS GovernorId, t.uid AS Uid, t.kid AS Kid, t.tag AS Tag, "
        + "t.aid AS Aid, t.group_id AS GroupId, g.name AS GroupName, t.note AS Note, t.alert_enabled AS AlertEnabled, t.created_utc AS CreatedUtc";

    private sealed class Row
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string Kind { get; set; } = "";
        public string TargetKey { get; set; } = "";
        public string? GovernorId { get; set; }
        public long? Uid { get; set; }
        public int? Kid { get; set; }
        public string? Tag { get; set; }
        public long? Aid { get; set; }
        public long? GroupId { get; set; }
        public string? GroupName { get; set; }
        public string? Note { get; set; }
        public bool AlertEnabled { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    private static TargetRow ToRow(Row r) =>
        new(
            r.Id,
            r.UserId,
            TargetKeys.ParseKind(r.Kind) ?? TargetKind.Player,
            r.TargetKey,
            r.GovernorId,
            r.Uid,
            r.Kid,
            r.Tag,
            r.Aid,
            r.GroupId,
            r.GroupName,
            r.Note,
            r.AlertEnabled,
            DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc)
        );

    public async Task<IReadOnlyList<TargetRow>> ListAsync(long userId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM user_targets t LEFT JOIN user_target_groups g ON g.id = t.group_id WHERE t.user_id = @userId ORDER BY t.created_utc DESC, t.id DESC",
                new { userId },
                ct: ct
            )
        )
            .Select(ToRow)
            .ToList();

    public async Task<TargetRow?> GetAsync(long userId, long id, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<Row>(
            $"SELECT {Columns} FROM user_targets t LEFT JOIN user_target_groups g ON g.id = t.group_id WHERE t.user_id = @userId AND t.id = @id",
            new { userId, id },
            ct: ct
        )
            is { } row
            ? ToRow(row)
            : null;

    public async Task<TargetRow?> FindAsync(long userId, TargetKind kind, string key, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<Row>(
            $"SELECT {Columns} FROM user_targets t LEFT JOIN user_target_groups g ON g.id = t.group_id WHERE t.user_id = @userId AND t.kind = @kind AND t.target_key = @key",
            new
            {
                userId,
                kind = TargetKeys.ToDb(kind),
                key,
            },
            ct: ct
        )
            is { } row
            ? ToRow(row)
            : null;

    public async Task<int> CountAsync(long userId, CancellationToken ct = default) =>
        (int)(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_targets WHERE user_id = @userId", new { userId }, ct));

    /// <summary>
    /// Adds a target in one statement that also checks the cap, so two posts at once cannot go over it. Returns the new id, or null when the target
    /// exists already or the cap is reached (the caller tells the two apart by looking the target up).
    /// </summary>
    public async Task<long?> InsertAsync(
        long userId,
        TargetRef target,
        long? uid,
        long? aid,
        long? groupId,
        string? note,
        int cap,
        CancellationToken ct = default
    )
    {
        var now = time.GetUtcNow().UtcDateTime;
        var affected = await db.ExecuteAsync(
            """
            INSERT IGNORE INTO user_targets (user_id, kind, target_key, governor_id, uid, kid, tag, aid, group_id, note, created_utc, updated_utc)
            SELECT @userId, @kind, @key, @governorId, @uid, @kid, @tag, @aid, @groupId, @note, @now, @now FROM DUAL
            WHERE (SELECT COUNT(*) FROM user_targets WHERE user_id = @userId) < @cap
            """,
            new
            {
                userId,
                kind = TargetKeys.ToDb(target.Kind),
                key = target.Key,
                governorId = target.GovernorId,
                uid,
                kid = target.Kid,
                tag = target.Tag,
                aid,
                groupId,
                note,
                now,
                cap,
            },
            ct
        );
        return affected > 0 ? (await FindAsync(userId, target.Kind, target.Key, ct))?.Id : null;
    }

    public Task<int> UpdateAsync(long userId, long id, string? note, long? groupId, bool alertEnabled, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE user_targets SET note = @note, group_id = @groupId, alert_enabled = @alertEnabled, updated_utc = @now WHERE user_id = @userId AND id = @id",
            new
            {
                userId,
                id,
                note,
                groupId,
                alertEnabled,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        );

    public Task<int> SetGroupAsync(long userId, long id, long? groupId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE user_targets SET group_id = @groupId, updated_utc = @now WHERE user_id = @userId AND id = @id",
            new
            {
                userId,
                id,
                groupId,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        );

    /// <summary>Fills in the uid or aid of a target the first time a snapshot exists. Never replaces one that is set.</summary>
    public Task<int> FillIdsAsync(long id, long? uid, long? aid, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE user_targets SET uid = COALESCE(uid, @uid), aid = COALESCE(aid, @aid) WHERE id = @id",
            new
            {
                id,
                uid,
                aid,
            },
            ct
        );

    public async Task<int> DeleteAsync(long userId, long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM user_targets WHERE user_id = @userId AND id = @id", new { userId, id }, ct);

    // ---- groups ----

    public async Task<IReadOnlyList<TargetGroup>> GroupsAsync(long userId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<GroupRow>(
                "SELECT g.id AS Id, g.name AS Name, (SELECT COUNT(*) FROM user_targets t WHERE t.group_id = g.id) AS Count "
                    + "FROM user_target_groups g WHERE g.user_id = @userId ORDER BY g.sort_order, g.id",
                new { userId },
                ct: ct
            )
        )
            .Select(g => new TargetGroup(g.Id, g.Name, (int)g.Count))
            .ToList();

    private sealed class GroupRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public long Count { get; set; }
    }

    public async Task<int> GroupCountAsync(long userId, CancellationToken ct = default) =>
        (int)(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_target_groups WHERE user_id = @userId", new { userId }, ct));

    /// <summary>The user's group with this name (the match ignores case, as the unique key does), or null.</summary>
    public Task<long?> GroupIdAsync(long userId, string name, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<long?>(
            "SELECT id FROM user_target_groups WHERE user_id = @userId AND name = @name",
            new { userId, name },
            ct
        );

    public async Task<bool> GroupOwnedAsync(long userId, long groupId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM user_target_groups WHERE user_id = @userId AND id = @groupId",
            new { userId, groupId },
            ct
        ) > 0;

    /// <summary>Creates the group (below the user's group limit) and returns its id; returns the existing one for a name that exists; null when over the limit.</summary>
    public async Task<long?> EnsureGroupAsync(long userId, string name, int maxGroups, CancellationToken ct = default)
    {
        if (await GroupIdAsync(userId, name, ct) is { } existing)
            return existing;
        await db.ExecuteAsync(
            """
            INSERT IGNORE INTO user_target_groups (user_id, name, sort_order)
            SELECT @userId, @name, COALESCE((SELECT MAX(sort_order) + 1 FROM user_target_groups WHERE user_id = @userId), 0) FROM DUAL
            WHERE (SELECT COUNT(*) FROM user_target_groups WHERE user_id = @userId) < @maxGroups
            """,
            new
            {
                userId,
                name,
                maxGroups,
            },
            ct
        );
        return await GroupIdAsync(userId, name, ct);
    }

    /// <summary>Renames a group. False when the id is not the user's or the new name is taken by another of their groups.</summary>
    public async Task<bool> RenameGroupAsync(long userId, long groupId, string name, CancellationToken ct = default)
    {
        if (await GroupIdAsync(userId, name, ct) is { } other && other != groupId)
            return false;
        return await db.ExecuteAsync(
                "UPDATE user_target_groups SET name = @name WHERE user_id = @userId AND id = @groupId",
                new
                {
                    userId,
                    groupId,
                    name,
                },
                ct
            ) > 0
            || await GroupOwnedAsync(userId, groupId, ct);
    }

    /// <summary>Deletes a group; its targets stay, ungrouped (the foreign key sets their group to null).</summary>
    public async Task<int> DeleteGroupAsync(long userId, long groupId, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM user_target_groups WHERE user_id = @userId AND id = @groupId", new { userId, groupId }, ct);

    private sealed class LastChangeRow
    {
        public string EntityKind { get; set; } = "";
        public long EntityId { get; set; }
        public string Kind { get; set; } = "";
        public DateTime Day { get; set; }
    }

    /// <summary>
    /// The newest change event of each player (by uid) and alliance (by aid): its kind and day. One query per entity kind. Never returns
    /// <c>moved_city</c>, so the list cannot show a location the visitor's access does not allow.
    /// </summary>
    public async Task<IReadOnlyDictionary<(string EntityKind, long Id), (string Kind, DateOnly Day)>> LastChangesAsync(
        IReadOnlyCollection<long> uids,
        IReadOnlyCollection<long> aids,
        CancellationToken ct = default
    )
    {
        var result = new Dictionary<(string, long), (string, DateOnly)>();
        foreach (var (entityKind, ids) in new[] { ("player", uids), ("alliance", aids) })
        {
            if (ids.Count == 0)
                continue;
            var rows = await db.QueryAsync<LastChangeRow>(
                "SELECT e.entity_kind AS EntityKind, e.entity_id AS EntityId, e.kind AS Kind, e.day AS Day FROM change_events e "
                    + "JOIN (SELECT MAX(id) AS id FROM change_events WHERE entity_kind = @entityKind AND entity_id IN @ids AND kind <> 'moved_city' GROUP BY entity_id) m ON m.id = e.id",
                new { entityKind, ids = ids.ToArray() },
                readOnly: true,
                ct: ct
            );
            foreach (var r in rows)
                result[(r.EntityKind, r.EntityId)] = (r.Kind, DateOnly.FromDateTime(r.Day));
        }

        return result;
    }

    private sealed class LatestRow
    {
        public long Id { get; set; }
        public DateTime Day { get; set; }
        public string? Name { get; set; }
        public long? Power { get; set; }
    }

    /// <summary>
    /// The newest stored snapshot of each player (uid), alliance (aid) and kingdom, however old: name, power and day. The list reads the 7-day
    /// window for the change, so a target last stored before that window would otherwise lose its name and age and never get the "No data" chip.
    /// </summary>
    public async Task<(IReadOnlyDictionary<long, WatchedChange> Players, IReadOnlyDictionary<long, WatchedChange> Alliances, IReadOnlyDictionary<int, WatchedChange> Kingdoms)> LatestAsync(
        IReadOnlyCollection<long> uids,
        IReadOnlyCollection<long> aids,
        IReadOnlyCollection<int> kids,
        CancellationToken ct = default
    )
    {
        async Task<Dictionary<long, WatchedChange>> Read(string sql, IReadOnlyCollection<long> ids)
        {
            if (ids.Count == 0)
                return [];
            var rows = await db.QueryAsync<LatestRow>(sql, new { ids = ids.Distinct().ToArray() }, readOnly: true, ct: ct);
            return rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => new WatchedChange(g.First().Name, g.First().Power, null, DateOnly.FromDateTime(g.First().Day)));
        }

        var players = await Read(
            "SELECT s.uid AS Id, s.day AS Day, s.nick_name AS Name, s.power AS Power FROM player_snapshots s "
                + "JOIN (SELECT uid, MAX(day) AS day FROM player_snapshots WHERE uid IN @ids GROUP BY uid) m ON m.uid = s.uid AND m.day = s.day",
            uids
        );
        var alliances = await Read(
            "SELECT s.aid AS Id, s.day AS Day, s.name AS Name, s.power AS Power FROM alliance_snapshots s "
                + "JOIN (SELECT aid, MAX(day) AS day FROM alliance_snapshots WHERE aid IN @ids GROUP BY aid) m ON m.aid = s.aid AND m.day = s.day",
            aids
        );
        var kingdoms = await Read(
            "SELECT s.kid AS Id, s.day AS Day, NULL AS Name, s.power AS Power FROM kingdom_snapshots s "
                + "JOIN (SELECT kid, MAX(day) AS day FROM kingdom_snapshots WHERE kid IN @ids GROUP BY kid) m ON m.kid = s.kid AND m.day = s.day",
            kids.Select(k => (long)k).ToList()
        );
        return (players, alliances, kingdoms.ToDictionary(k => (int)k.Key, k => k.Value));
    }

    // ---- the daily job, quota and privacy ----

    private sealed class TrackedRow
    {
        public string? GovernorId { get; set; }
        public long? Uid { get; set; }
        public int? Kid { get; set; }
        public string? Tag { get; set; }
        public long? Aid { get; set; }
        public long Watchers { get; set; }
        public DateTime? LastDay { get; set; }
        public DateTime? FirstUtc { get; set; }
    }

    /// <summary>
    /// Every distinct entity users track, with the number of users tracking it and the day of its newest stored snapshot (null when none), for the
    /// snapshot job to order and cap. One query per kind; the newest-day lookups use the snapshot tables' own keys.
    /// </summary>
    public async Task<IReadOnlyList<TrackedEntity>> TrackedAsync(TargetKind kind, CancellationToken ct = default)
    {
        string sql = kind switch
        {
            // A target added before its first snapshot has no uid or aid stored; it is resolved here from the snapshots, so a target the job has
            // already read is not ranked "never stored" for ever (which would starve the others under the cap) until someone opens their list.
            TargetKind.Player =>
                "SELECT r.GovernorId, r.Uid, r.Watchers, r.FirstUtc, (SELECT MAX(s.day) FROM player_snapshots s WHERE s.uid = r.Uid) AS LastDay FROM "
                    + "(SELECT g.GovernorId, COALESCE(g.Uid, (SELECT p.uid FROM player_snapshots p WHERE p.governor_id = CAST(g.GovernorId AS UNSIGNED) ORDER BY p.day DESC LIMIT 1)) AS Uid, g.Watchers, g.FirstUtc FROM "
                    + "(SELECT governor_id AS GovernorId, MAX(uid) AS Uid, COUNT(*) AS Watchers, MIN(created_utc) AS FirstUtc FROM user_targets WHERE kind = 'player' GROUP BY governor_id) g) r",
            TargetKind.Alliance =>
                "SELECT r.Kid, r.Tag, r.Aid, r.Watchers, r.FirstUtc, (SELECT MAX(s.day) FROM alliance_snapshots s WHERE s.aid = r.Aid) AS LastDay FROM "
                    + "(SELECT g.Kid, g.Tag, COALESCE(g.Aid, (SELECT a.aid FROM alliance_snapshots a WHERE a.kid = g.Kid AND a.tag = g.Tag ORDER BY a.day DESC LIMIT 1)) AS Aid, g.Watchers, g.FirstUtc FROM "
                    + "(SELECT kid AS Kid, tag AS Tag, MAX(aid) AS Aid, COUNT(*) AS Watchers, MIN(created_utc) AS FirstUtc FROM user_targets WHERE kind = 'alliance' GROUP BY kid, tag) g) r",
            _ => "SELECT g.Kid, g.Watchers, g.FirstUtc, (SELECT MAX(s.day) FROM kingdom_snapshots s WHERE s.kid = g.Kid) AS LastDay FROM "
                + "(SELECT kid AS Kid, COUNT(*) AS Watchers, MIN(created_utc) AS FirstUtc FROM user_targets WHERE kind = 'kingdom' GROUP BY kid) g",
        };
        var rows = await db.QueryAsync<TrackedRow>(sql, ct: ct);
        return rows.Select(r => new TrackedEntity(
                kind,
                kind switch
                {
                    TargetKind.Player => r.GovernorId ?? "",
                    TargetKind.Alliance => (r.Kid ?? 0).ToString(CultureInfo.InvariantCulture) + "/" + r.Tag,
                    _ => (r.Kid ?? 0).ToString(CultureInfo.InvariantCulture),
                },
                r.Kid,
                r.Tag,
                r.GovernorId,
                r.Uid,
                r.Aid,
                (int)r.Watchers,
                r.LastDay is { } d ? DateOnly.FromDateTime(d) : null,
                r.FirstUtc
            ))
            .Where(e => e.Key.Length > 0)
            .ToList();
    }

    /// <summary>The distinct players, alliances and kingdoms tracked by anyone, the owner's Featured entries included (each counted once).</summary>
    public async Task<TargetCounts> DistinctCountsAsync(CancellationToken ct = default)
    {
        var players = new HashSet<string>(StringComparer.Ordinal);
        var alliances = new HashSet<string>(StringComparer.Ordinal);
        var kingdoms = new HashSet<int>();
        foreach (
            var r in await db.QueryAsync<TrackedRow>(
                "SELECT DISTINCT governor_id AS GovernorId, kid AS Kid, tag AS Tag FROM user_targets WHERE kind IN ('player','alliance')",
                readOnly: true,
                ct: ct
            )
        )
        {
            if (r.GovernorId is not null)
                players.Add(r.GovernorId);
            else if (r.Kid is { } k && r.Tag is not null)
                alliances.Add(k.ToString(CultureInfo.InvariantCulture) + "/" + r.Tag);
        }

        foreach (
            var kid in await db.QueryAsync<int>(
                "SELECT DISTINCT kid FROM user_targets WHERE kind = 'kingdom' AND kid IS NOT NULL",
                readOnly: true,
                ct: ct
            )
        )
            kingdoms.Add(kid);
        foreach (
            var r in await db.QueryAsync<FeaturedRow>(
                "SELECT DISTINCT kind AS Kind, governor_id AS GovernorId, kid AS Kid, tag AS Tag FROM watchlist",
                readOnly: true,
                ct: ct
            )
        )
        {
            if (r.Kind == "player" && r.GovernorId is { } g)
                players.Add(g.ToString(CultureInfo.InvariantCulture));
            else if (r.Kind == "alliance" && r.Kid is { } k && r.Tag is not null)
                alliances.Add(k.ToString(CultureInfo.InvariantCulture) + "/" + r.Tag);
        }

        return new TargetCounts(players.Count, alliances.Count, kingdoms.Count);
    }

    /// <summary>The distinct players, alliances and kingdoms members track (the owner's Featured list not counted): what the daily job may refresh for them.</summary>
    public async Task<TargetCounts> UserDistinctCountsAsync(CancellationToken ct = default) =>
        new(
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(DISTINCT governor_id) FROM user_targets WHERE kind = 'player'", null, ct),
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(DISTINCT kid, tag) FROM user_targets WHERE kind = 'alliance'", null, ct),
            (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(DISTINCT kid) FROM user_targets WHERE kind = 'kingdom'", null, ct)
        );

    private sealed class FeaturedRow
    {
        public string Kind { get; set; } = "";
        public long? GovernorId { get; set; }
        public int? Kid { get; set; }
        public string? Tag { get; set; }
    }

    /// <summary>Removes every player target of a player who opted out (by governor id, and by uid for targets stored with one). Alerts go with them (cascade).</summary>
    public Task<int> DeleteForPlayerAsync(string governorId, long? uid, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "DELETE FROM user_targets WHERE kind = 'player' AND (governor_id = @governorId OR (@uid IS NOT NULL AND uid = @uid))",
            new { governorId, uid },
            ct
        );

    /// <summary>Deletes alerts created before <paramref name="before"/>, at most <paramref name="batch"/> at a time; returns how many went.</summary>
    public Task<int> PruneAlertsAsync(DateTime before, int batch, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM target_alerts WHERE created_utc < @before ORDER BY id LIMIT @batch", new { before, batch }, ct);

    // ---- alerts (written by S4-k; read here so the Home and the page can list them) ----

    private sealed class AlertRow
    {
        public long Id { get; set; }
        public long TargetId { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? ReadUtc { get; set; }
        public string Kind { get; set; } = "";
        public string TargetKey { get; set; } = "";
        public int? Kid { get; set; }
        public string? Tag { get; set; }
        public long? EventId { get; set; }
        public decimal? Pct { get; set; }
        public long? Delta { get; set; }
    }

    /// <summary>A stored alert before it is shaped into a <see cref="TargetAlert"/>.</summary>
    public sealed record StoredAlert(
        long Id,
        long TargetId,
        DateTime CreatedUtc,
        DateTime? ReadUtc,
        TargetKind Kind,
        string Key,
        int? Kid,
        string? Tag,
        long? EventId,
        decimal? Pct,
        long? Delta
    );

    public async Task<IReadOnlyList<StoredAlert>> AlertsAsync(long userId, DateTime? since, int take, CancellationToken ct = default) => (
            await db.QueryAsync<AlertRow>(
                "SELECT a.id AS Id, a.target_id AS TargetId, a.created_utc AS CreatedUtc, a.read_utc AS ReadUtc, t.kind AS Kind, t.target_key AS TargetKey, t.kid AS Kid, t.tag AS Tag, "
                    + "a.event_id AS EventId, a.pct AS Pct, a.delta AS Delta FROM target_alerts a JOIN user_targets t ON t.id = a.target_id "
                    + "WHERE a.user_id = @userId AND (@since IS NULL OR a.created_utc > @since) ORDER BY a.id DESC LIMIT @take",
                new
                {
                    userId,
                    since,
                    take = Math.Clamp(take, 1, 200),
                },
                ct: ct
            )
        ).Select(r => new StoredAlert(r.Id, r.TargetId, DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc), r.ReadUtc is { } read ? DateTime.SpecifyKind(read, DateTimeKind.Utc) : null, TargetKeys.ParseKind(r.Kind) ?? TargetKind.Player, r.TargetKey, r.Kid, r.Tag, r.EventId, r.Pct, r.Delta)).ToList();

    public Task<int> MarkAlertsReadAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE target_alerts SET read_utc = @now WHERE user_id = @userId AND read_utc IS NULL",
            new { userId, now = time.GetUtcNow().UtcDateTime },
            ct
        );

    public async Task<int> UnreadAlertsAsync(long userId, CancellationToken ct = default) =>
        (int)(
            await db.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM target_alerts WHERE user_id = @userId AND read_utc IS NULL",
                new { userId },
                ct
            )
        );
}
