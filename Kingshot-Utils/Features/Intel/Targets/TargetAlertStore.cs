using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>The entities that have at least one alert-enabled target: the matcher's in-memory filter, so events about anyone else cost no query.</summary>
public sealed record AlertTracked(IReadOnlySet<long> Uids, IReadOnlySet<long> Aids, IReadOnlySet<int> Kids)
{
    public static AlertTracked Empty { get; } = new(new HashSet<long>(), new HashSet<long>(), new HashSet<int>());
}

/// <summary>SQL of target alerts (spec S4 §6.3, table <c>target_alerts</c> from migration 0089): who to alert, writing the alert rows, the limits' counts and a member's alert rules.</summary>
public sealed class TargetAlertStore(IMySqlDb db)
{
    private const string TargetColumns =
        "id AS Id, user_id AS UserId, kind AS Kind, target_key AS TargetKey, uid AS Uid, aid AS Aid, kid AS Kid, alert_pct AS AlertPct, alert_mask AS AlertMask, created_utc AS CreatedUtc";

    // A target added before its first snapshot has no uid or aid stored (TargetSummaries fills them in only when its list is opened). Like the
    // snapshot job's tracked query, alerts resolve a missing one from the newest snapshot, so such a target is not left out of alerts.
    private const string UidResolved =
        "COALESCE(t.uid, (SELECT p.uid FROM player_snapshots p WHERE p.governor_id = CAST(t.governor_id AS UNSIGNED) ORDER BY p.day DESC LIMIT 1))";
    private const string AidResolved =
        "COALESCE(t.aid, (SELECT a.aid FROM alliance_snapshots a WHERE a.kid = t.kid AND a.tag = t.tag ORDER BY a.day DESC LIMIT 1))";
    private const string ResolvedColumns =
        "t.id AS Id, t.user_id AS UserId, t.kind AS Kind, t.target_key AS TargetKey, " + UidResolved + " AS Uid, " + AidResolved + " AS Aid, t.kid AS Kid, t.alert_pct AS AlertPct, t.alert_mask AS AlertMask, t.created_utc AS CreatedUtc";

    private sealed class TargetRowDto
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string Kind { get; set; } = "";
        public string TargetKey { get; set; } = "";
        public long? Uid { get; set; }
        public long? Aid { get; set; }
        public int? Kid { get; set; }
        public decimal? AlertPct { get; set; }
        public int AlertMask { get; set; }
        public DateTime? CreatedUtc { get; set; }
    }

    private static AlertTarget Shape(TargetRowDto r) =>
        new(r.Id, r.UserId, TargetKeys.ParseKind(r.Kind) ?? TargetKind.Player, r.TargetKey, r.Uid, r.Aid, r.Kid, r.AlertPct, r.AlertMask, r.CreatedUtc);

    private sealed class TrackedDto
    {
        public string Kind { get; set; } = "";
        public long? Uid { get; set; }
        public long? Aid { get; set; }
        public int? Kid { get; set; }
    }

    /// <summary>The uids, aids and kingdom numbers of every alert-enabled target (one distinct query).</summary>
    public async Task<AlertTracked> TrackedAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<TrackedDto>(
            $"SELECT DISTINCT t.kind AS Kind, {UidResolved} AS Uid, {AidResolved} AS Aid, t.kid AS Kid FROM user_targets t WHERE t.alert_enabled = 1",
            readOnly: true,
            ct: ct
        );
        var uids = new HashSet<long>();
        var aids = new HashSet<long>();
        var kids = new HashSet<int>();
        foreach (var r in rows)
        {
            switch (TargetKeys.ParseKind(r.Kind))
            {
                case TargetKind.Player when r.Uid is { } u:
                    uids.Add(u);
                    break;
                case TargetKind.Alliance when r.Aid is { } a:
                    aids.Add(a);
                    break;
                case TargetKind.Kingdom when r.Kid is { } k:
                    kids.Add(k);
                    break;
            }
        }

        return new AlertTracked(uids, aids, kids);
    }

    /// <summary>
    /// The alert-enabled targets a stored change may concern: a player's change reaches the player targets of that uid, and a transfer also the kingdom
    /// targets of either side; an alliance change reaches the alliance targets of that aid.
    /// </summary>
    public async Task<IReadOnlyList<AlertTarget>> ForEventAsync(string entityKind, long entityId, int? kidFrom, int? kidTo, CancellationToken ct = default)
    {
        // The inner query keeps only targets that could match (the stored id, or none stored yet), so the snapshot lookup runs for few rows.
        var sql = entityKind == ChangeKinds.Alliance
            ? $"SELECT * FROM (SELECT {ResolvedColumns} FROM user_targets t WHERE t.alert_enabled = 1 AND t.kind = 'alliance' AND (t.aid = @entityId OR t.aid IS NULL)) x WHERE x.Kind = 'alliance' AND x.Aid = @entityId"
            : $"SELECT * FROM (SELECT {ResolvedColumns} FROM user_targets t WHERE t.alert_enabled = 1 AND ((t.kind = 'player' AND (t.uid = @entityId OR t.uid IS NULL)) OR (t.kind = 'kingdom' AND t.kid IN (@kidFrom, @kidTo)))) x WHERE (x.Kind = 'player' AND x.Uid = @entityId) OR x.Kind = 'kingdom'";
        var rows = await db.QueryAsync<TargetRowDto>(sql, new { entityId, kidFrom = kidFrom ?? -1, kidTo = kidTo ?? -1 }, ct: ct);
        return rows.Select(Shape).ToList();
    }

    /// <summary>The alert-enabled kingdom targets (the daily kingdom power check).</summary>
    public async Task<IReadOnlyList<AlertTarget>> KingdomTargetsAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<TargetRowDto>($"SELECT {TargetColumns} FROM user_targets WHERE alert_enabled = 1 AND kind = 'kingdom' AND kid IS NOT NULL", readOnly: true, ct: ct)).Select(Shape).ToList();

    /// <summary>Writes the alert for a change; false when the pair already has one (the unique key).</summary>
    public async Task<bool> InsertEventAlertAsync(long userId, long targetId, long eventId, DateTime now, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "INSERT IGNORE INTO target_alerts (user_id, target_id, event_id, created_utc) VALUES (@userId, @targetId, @eventId, @now)",
            new { userId, targetId, eventId, now },
            ct
        ) > 0;

    /// <summary>Writes a kingdom power move (no change event: day, percent and delta are stored); false when the target already has one for that day. The percent is held to the column's range (DECIMAL(7,2)).</summary>
    public async Task<bool> InsertKingdomAlertAsync(long userId, long targetId, DateOnly day, decimal pct, long delta, DateTime now, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "INSERT IGNORE INTO target_alerts (user_id, target_id, event_id, kingdom_day, pct, delta, created_utc) VALUES (@userId, @targetId, NULL, @day, @pct, @delta, @now)",
            new { userId, targetId, day = day.ToDateTime(TimeOnly.MinValue), pct = Math.Clamp(pct, -99999.99m, 99999.99m), delta, now },
            ct
        ) > 0;

    /// <summary>
    /// How many alerts of the member's were pushed (or would have been) since <paramref name="since"/>, for the per-day ceiling. Roster alerts count only up to
    /// <paramref name="rosterCap"/> per target and change day, because the rest are stored but never pushed and must not use up the member's allowance.
    /// </summary>
    public async Task<int> CountPushedSinceAsync(long userId, DateTime since, int rosterCap, CancellationToken ct = default) =>
        (int)
            await db.ExecuteScalarAsync<long>(
                "SELECT COALESCE(SUM(n), 0) FROM ("
                    + "SELECT COUNT(*) AS n FROM target_alerts a LEFT JOIN change_events c ON c.id = a.event_id "
                    + "WHERE a.user_id = @userId AND a.created_utc >= @since AND (c.id IS NULL OR c.kind NOT IN ('member_joined', 'member_left')) "
                    + "UNION ALL "
                    + "SELECT LEAST(COUNT(*), @rosterCap) FROM target_alerts a JOIN change_events c ON c.id = a.event_id "
                    + "WHERE a.user_id = @userId AND a.created_utc >= @since AND c.kind IN ('member_joined', 'member_left') GROUP BY a.target_id, c.day"
                    + ") q",
                new { userId, since, rosterCap = Math.Max(1, rosterCap) },
                ct
            );

    /// <summary>How many roster alerts (members joined or left) the target already has for a change day (the per-alliance daily cap).</summary>
    public async Task<int> RosterCountAsync(long targetId, DateOnly day, CancellationToken ct = default) =>
        (int)
            await db.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM target_alerts a JOIN change_events c ON c.id = a.event_id WHERE a.target_id = @targetId AND c.day = @day AND c.kind IN ('member_joined', 'member_left')",
                new { targetId, day = day.ToDateTime(TimeOnly.MinValue) },
                ct
            );

    private sealed class SettingDto
    {
        public long Id { get; set; }
        public decimal? AlertPct { get; set; }
        public int AlertMask { get; set; }
    }

    /// <summary>The member's own alert rules by target id (only targets that differ from the defaults need a row, but every target is listed).</summary>
    public async Task<IReadOnlyDictionary<long, TargetAlertSetting>> SettingsAsync(long userId, CancellationToken ct = default) =>
        (await db.QueryAsync<SettingDto>("SELECT id AS Id, alert_pct AS AlertPct, alert_mask AS AlertMask FROM user_targets WHERE user_id = @userId", new { userId }, ct: ct)).ToDictionary(
            r => r.Id,
            r => new TargetAlertSetting(r.AlertPct, r.AlertMask)
        );

    public Task<int> SetSettingsAsync(long userId, long id, decimal? pct, int mask, DateTime now, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE user_targets SET alert_pct = @pct, alert_mask = @mask, updated_utc = @now WHERE user_id = @userId AND id = @id",
            new { userId, id, pct, mask, now },
            ct
        );
}
