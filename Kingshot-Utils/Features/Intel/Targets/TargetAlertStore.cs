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
            "SELECT DISTINCT kind AS Kind, uid AS Uid, aid AS Aid, kid AS Kid FROM user_targets WHERE alert_enabled = 1",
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
        var sql = entityKind == ChangeKinds.Alliance
            ? $"SELECT {TargetColumns} FROM user_targets WHERE alert_enabled = 1 AND kind = 'alliance' AND aid = @entityId"
            : $"SELECT {TargetColumns} FROM user_targets WHERE alert_enabled = 1 AND ((kind = 'player' AND uid = @entityId) OR (kind = 'kingdom' AND kid IN (@kidFrom, @kidTo)))";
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

    /// <summary>How many alerts the member has received since <paramref name="since"/> (the per-day ceiling).</summary>
    public async Task<int> CountSinceAsync(long userId, DateTime since, CancellationToken ct = default) =>
        (int)await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM target_alerts WHERE user_id = @userId AND created_utc >= @since", new { userId, since }, ct);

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
