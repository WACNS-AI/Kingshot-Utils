using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Notifications;

public sealed class MessageRow
{
    public long Id { get; set; }
    public string TypeKey { get; set; } = "";
    public string DedupeKey { get; set; } = "";
    public string Scope { get; set; } = "";
    public string? ScopeRef { get; set; }
    public string Args { get; set; } = "{}";
    public string? Url { get; set; }
    public string? SubjectGovernorId { get; set; }
    public DateTime? EventUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public string State { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

/// <summary>A delivery joined with its message: what the delivery job needs to decide, render and send.</summary>
public sealed class DueDelivery
{
    public long Id { get; set; }
    public long MessageId { get; set; }
    public string Channel { get; set; } = "";
    public long? UserId { get; set; }
    public long? TargetId { get; set; }
    public string? DeliveryArgs { get; set; }
    public string? SubjectGovernorId { get; set; }
    public string Status { get; set; } = "";
    public int Priority { get; set; }
    public int Attempts { get; set; }
    public DateTime DeliverAfterUtc { get; set; }
    public string TypeKey { get; set; } = "";
    public string DedupeKey { get; set; } = "";
    public string MessageArgs { get; set; } = "{}";
    public string? Url { get; set; }
    public DateTime? EventUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
}

public sealed record DeliveryInsert(
    long MessageId,
    string Channel,
    long? UserId,
    long? TargetId,
    string? ArgsJson,
    string? SubjectGovernorId,
    int Priority,
    DateTime DeliverAfterUtc,
    DateTime CreatedUtc
);

/// <summary>Which users a fan-out page may return. Every part narrows the page in SQL, so memory stays flat.</summary>
/// <param name="SeenSince">Only users seen since then (in-app broadcasts).</param>
/// <param name="OwnerOnly">Only users with the owner role.</param>
/// <param name="MinPlanRank">Only users whose plan ranks at least this high (the default plan counts for users with none).</param>
/// <param name="ExcludeAutoRedeem">Leave out users whose governor is registered for auto-redeem and not paused.</param>
/// <param name="ExcludeClaimedCodeId">Leave out users whose governor already claimed this gift code (a <c>success</c> or <c>already</c> redemption).</param>
/// <param name="PerUserFeature">A feature whose audience SQL cannot express (verified, officer): each candidate is checked with the access service.</param>
public sealed record AudienceFilter(
    DateTime? SeenSince,
    bool OwnerOnly,
    int? MinPlanRank,
    bool ExcludeAutoRedeem,
    long? ExcludeClaimedCodeId = null,
    string? PerUserFeature = null
);

public sealed class UserDeliveryInfo
{
    public long UserId { get; set; }
    public bool Banned { get; set; }
    public string? Culture { get; set; }
    public string? TimeZoneId { get; set; }
    public bool? QuietEnabled { get; set; }
    public int? QuietStartMin { get; set; }
    public int? QuietEndMin { get; set; }
    public bool? HideDetails { get; set; }
}

public sealed record ChannelCounts(string Channel, int Sent, int Failed, int Skipped, int Queued);

public sealed record TemplateRow(string TypeKey, string Culture, string Title, string Body);

/// <summary>The send log's filters; a null part does not narrow.</summary>
public sealed record LogQuery(string? TypeKey, string? Channel, string? Status, long? UserId);

/// <summary>One line of the send log: what went where and how it ended. No text, no arguments, no error message.</summary>
public sealed class LogRow
{
    public long Id { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string TypeKey { get; set; } = "";
    public string Channel { get; set; } = "";
    public long? UserId { get; set; }
    public long? TargetId { get; set; }
    public string Status { get; set; } = "";
    public string? SkipReason { get; set; }
    public int Attempts { get; set; }

    /// <summary>The user's id, or <c>target {id}</c> for a delivery to an alliance or site channel.</summary>
    public string Recipient => UserId is { } u ? u.ToString(System.Globalization.CultureInfo.InvariantCulture) : TargetId is { } t ? "target " + t.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
}

/// <summary>All SQL of the notifier core. Messages, deliveries, the user's choices and the owner's text overrides.</summary>
public sealed class NotificationStore(IMySqlDb db)
{
    private const string OpenStatuses = "'queued','deferred'";

    // ---- messages ----

    /// <summary>The newest message with this key (the plain key or one made by a later window, <c>key#unix</c>).</summary>
    public async Task<MessageRow?> LatestForKeyAsync(string typeKey, string dedupeKey, CancellationToken ct)
    {
        var rows = await db.QueryAsync<MessageRow>(
            $"""
            SELECT id, type_key, dedupe_key, scope, scope_ref, args, url, subject_governor_id, event_utc, expires_utc, state, created_utc
            FROM notification_message
            WHERE type_key = @typeKey AND (dedupe_key = @key OR dedupe_key LIKE @pattern {SqlLike.EscapeClause})
            ORDER BY id DESC LIMIT 1
            """,
            new { typeKey, key = dedupeKey, pattern = SqlLike.Escape(dedupeKey) + "#%" },
            ct: ct
        );
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>Inserts the message; null when the unique (type, key) was taken in the meantime.</summary>
    public async Task<long?> InsertMessageAsync(
        string typeKey,
        string dedupeKey,
        string scope,
        string? scopeRef,
        string argsJson,
        string? url,
        string? subjectGovernorId,
        DateTime? eventUtc,
        DateTime expiresUtc,
        string state,
        DateTime now,
        CancellationToken ct
    ) =>
        await db.ExecuteScalarAsync<long?>(
            """
            INSERT IGNORE INTO notification_message
                (type_key, dedupe_key, scope, scope_ref, args, url, subject_governor_id, event_utc, expires_utc, state, created_utc)
            VALUES (@typeKey, @dedupeKey, @scope, @scopeRef, @argsJson, @url, @subjectGovernorId, @eventUtc, @expiresUtc, @state, @now);
            SELECT IF(ROW_COUNT() = 1, LAST_INSERT_ID(), NULL);
            """,
            new
            {
                typeKey,
                dedupeKey,
                scope,
                scopeRef,
                argsJson,
                url,
                subjectGovernorId,
                eventUtc,
                expiresUtc,
                state,
                now,
            },
            ct
        );

    public async Task<long?> FindMessageIdAsync(string typeKey, string dedupeKey, CancellationToken ct) =>
        await db.ExecuteScalarAsync<long?>(
            "SELECT id FROM notification_message WHERE type_key = @typeKey AND dedupe_key = @dedupeKey",
            new { typeKey, dedupeKey },
            ct
        );

    public Task<IReadOnlyList<MessageRow>> PendingAsync(int limit, CancellationToken ct) =>
        db.QueryAsync<MessageRow>(
            """
            SELECT id, type_key, dedupe_key, scope, scope_ref, args, url, subject_governor_id, event_utc, expires_utc, state, created_utc
            FROM notification_message WHERE state = 'pending' ORDER BY id LIMIT @limit
            """,
            new { limit },
            ct: ct
        );

    public Task<int> SetMessageStateAsync(long id, string state, CancellationToken ct) =>
        db.ExecuteAsync("UPDATE notification_message SET state = @state WHERE id = @id AND state = 'pending'", new { id, state }, ct);

    // ---- deliveries ----

    /// <summary>Inserts rows in chunks; a row that already exists (same message, channel, recipient and subject) is skipped. Returns rows written.</summary>
    public async Task<int> InsertDeliveriesAsync(IReadOnlyList<DeliveryInsert> rows, CancellationToken ct)
    {
        const int Chunk = 500;
        var written = 0;
        for (var start = 0; start < rows.Count; start += Chunk)
        {
            var part = rows.Skip(start).Take(Chunk).ToList();
            var sql = new StringBuilder(
                "INSERT IGNORE INTO notification_delivery (message_id, channel, user_id, target_id, args, subject_governor_id, status, priority, deliver_after_utc, created_utc) VALUES "
            );
            var p = new DynamicParameters();
            for (var i = 0; i < part.Count; i++)
            {
                var r = part[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(System.Globalization.CultureInfo.InvariantCulture, $"(@m{i},@c{i},@u{i},@t{i},@a{i},@g{i},'queued',@p{i},@d{i},@n{i})");
                p.Add($"m{i}", r.MessageId);
                p.Add($"c{i}", r.Channel);
                p.Add($"u{i}", r.UserId);
                p.Add($"t{i}", r.TargetId);
                p.Add($"a{i}", r.ArgsJson);
                p.Add($"g{i}", r.SubjectGovernorId);
                p.Add($"p{i}", r.Priority);
                p.Add($"d{i}", r.DeliverAfterUtc);
                p.Add($"n{i}", r.CreatedUtc);
            }

            written += await db.ExecuteAsync(sql.ToString(), p, ct);
        }

        return written;
    }

    /// <summary>
    /// Claims up to <paramref name="limit"/> due deliveries for one pass, atomically: the rows are read with <c>FOR UPDATE SKIP LOCKED</c>
    /// and, in the same transaction, their <c>deliver_after_utc</c> is moved to <paramref name="leaseUntil"/>, so they stop being due. A
    /// second pass running at the same time (another node, or a pass that outlives its tick) skips the locked rows and then finds them no
    /// longer due, so each row is sent by one pass only. The pass writes every claimed row's outcome when it ends; a row whose pass died
    /// comes due again when the lease runs out.
    /// </summary>
    public async Task<IReadOnlyList<DueDelivery>> ClaimDueAsync(DateTime now, int limit, DateTime leaseUntil, CancellationToken ct)
    {
        IReadOnlyList<DueDelivery> claimed = [];
        await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    var rows = (
                        await conn.QueryAsync<DueDelivery>(
                                new CommandDefinition(
                                    $"""
                                    SELECT d.id, d.message_id, d.channel, d.user_id, d.target_id, d.args AS delivery_args, d.subject_governor_id, d.status, d.priority,
                                           d.attempts, d.deliver_after_utc, m.type_key, m.dedupe_key, m.args AS message_args, m.url, m.event_utc, m.expires_utc
                                    FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id
                                    WHERE d.status IN ({OpenStatuses}) AND d.deliver_after_utc <= @now
                                    ORDER BY d.priority DESC, d.id LIMIT @limit
                                    FOR UPDATE OF d SKIP LOCKED
                                    """,
                                    new { now, limit },
                                    tx,
                                    cancellationToken: ct
                                )
                            )
                            .ConfigureAwait(false)
                    ).AsList();
                    if (rows.Count > 0)
                        await conn.ExecuteAsync(
                                new CommandDefinition(
                                    "UPDATE notification_delivery SET deliver_after_utc = @leaseUntil WHERE id IN @ids",
                                    new { leaseUntil, ids = rows.Select(r => r.Id).ToList() },
                                    tx,
                                    cancellationToken: ct
                                )
                            )
                            .ConfigureAwait(false);
                    claimed = rows;
                },
                ct
            )
            .ConfigureAwait(false);
        return claimed;
    }

    /// <summary>Sets the outcome of deliveries. <paramref name="attempts"/> null keeps the count; <paramref name="deliverAfter"/> null keeps the time.</summary>
    public Task<int> SetStatusAsync(
        IReadOnlyCollection<long> ids,
        string status,
        string? skipReason,
        DateTime? sentUtc,
        string? lastError,
        int? attempts,
        DateTime? deliverAfter,
        string? argsJson,
        CancellationToken ct
    ) =>
        ids.Count == 0
            ? Task.FromResult(0)
            : db.ExecuteAsync(
                """
                UPDATE notification_delivery
                SET status = @status, skip_reason = @skipReason, sent_utc = COALESCE(@sentUtc, sent_utc), last_error = @lastError,
                    attempts = COALESCE(@attempts, attempts), deliver_after_utc = COALESCE(@deliverAfter, deliver_after_utc),
                    args = COALESCE(@argsJson, args)
                WHERE id IN @ids
                """,
                new
                {
                    ids,
                    status,
                    skipReason,
                    sentUtc,
                    lastError,
                    attempts,
                    deliverAfter,
                    argsJson,
                },
                ct
            );

    /// <summary>Per user, how many deliveries of the channel were sent since <paramref name="since"/> (the daily cap).</summary>
    public async Task<IReadOnlyDictionary<long, int>> SentCountsAsync(string channel, IReadOnlyCollection<long> userIds, DateTime since, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<long, int>();
        var rows = await db.QueryAsync<(long UserId, int N)>(
            """
            SELECT user_id AS UserId, COUNT(*) AS N FROM notification_delivery
            WHERE channel = @channel AND status = 'sent' AND sent_utc >= @since AND user_id IN @userIds GROUP BY user_id
            """,
            new { channel, since, userIds },
            readOnly: true,
            ct: ct
        );
        return rows.ToDictionary(r => r.UserId, r => r.N);
    }

    public async Task<IReadOnlyDictionary<long, UserDeliveryInfo>> UserInfoAsync(IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<long, UserDeliveryInfo>();
        var rows = await db.QueryAsync<UserDeliveryInfo>(
            """
            SELECT u.id AS user_id, (u.banned_utc IS NOT NULL) AS banned, ul.culture, ul.time_zone_id,
                   ns.quiet_enabled, ns.quiet_start_min, ns.quiet_end_min, ns.hide_details
            FROM users u
            LEFT JOIN user_locale ul ON ul.user_id = u.id
            LEFT JOIN notification_user_settings ns ON ns.user_id = u.id
            WHERE u.id IN @userIds
            """,
            new { userIds },
            ct: ct
        );
        return rows.ToDictionary(r => r.UserId);
    }

    // ---- cancels (single deletes: no predicate delegates that would load every pending row) ----

    public async Task<int> CancelBySubjectAsync(string governorId, CancellationToken ct)
    {
        var n = await db.ExecuteAsync(
            $"DELETE FROM notification_delivery WHERE subject_governor_id = @governorId AND status IN ({OpenStatuses})",
            new { governorId },
            ct
        );
        await db.ExecuteAsync(
            "UPDATE notification_message SET state = 'cancelled' WHERE subject_governor_id = @governorId AND state = 'pending'",
            new { governorId },
            ct
        );
        return n;
    }

    public Task<int> CancelForUserAsync(long userId, string typeKey, string? governorId, CancellationToken ct) =>
        db.ExecuteAsync(
            $"""
            DELETE d FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id
            WHERE d.user_id = @userId AND m.type_key = @typeKey AND d.status IN ({OpenStatuses})
              AND (@governorId IS NULL OR d.subject_governor_id = @governorId)
            """,
            new { userId, typeKey, governorId },
            ct
        );

    public async Task<int> CancelByDedupeAsync(string typeKey, string dedupeKey, CancellationToken ct)
    {
        var args = new { typeKey, key = dedupeKey, pattern = SqlLike.Escape(dedupeKey) + "#%" };
        var n = await db.ExecuteAsync(
            $"""
            DELETE d FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id
            WHERE m.type_key = @typeKey AND (m.dedupe_key = @key OR m.dedupe_key LIKE @pattern {SqlLike.EscapeClause}) AND d.status IN ({OpenStatuses})
            """,
            args,
            ct
        );
        await db.ExecuteAsync(
            $"UPDATE notification_message SET state = 'cancelled' WHERE type_key = @typeKey AND (dedupe_key = @key OR dedupe_key LIKE @pattern {SqlLike.EscapeClause}) AND state = 'pending'",
            args,
            ct
        );
        return n;
    }

    // ---- fan-out audience ----

    /// <summary>The next page of user ids after <paramref name="afterId"/> that pass the filter, in id order.</summary>
    public Task<IReadOnlyList<long>> UserPageAsync(AudienceFilter f, long afterId, int limit, DateTime now, CancellationToken ct)
    {
        var sql = new StringBuilder("SELECT u.id FROM users u WHERE u.id > @afterId AND u.banned_utc IS NULL");
        sql.Append(FilterSql(f));
        sql.Append(" ORDER BY u.id LIMIT @limit");
        return db.QueryAsync<long>(
            sql.ToString(),
            new
            {
                afterId,
                limit,
                seenSince = f.SeenSince,
                now,
                minPlanRank = f.MinPlanRank,
                claimedCode = f.ExcludeClaimedCodeId,
            },
            ct: ct
        );
    }

    /// <summary>
    /// Of <paramref name="ids"/>, the users that pass the filter (not banned, and the owner role or plan rank the filter asks for). For a
    /// type whose people come from a source (sign-ups, hunt entries): the feature gate still applies to each of them.
    /// </summary>
    public async Task<IReadOnlySet<long>> PassingAsync(AudienceFilter f, IReadOnlyCollection<long> ids, DateTime now, CancellationToken ct)
    {
        var result = new HashSet<long>();
        var sql = "SELECT u.id FROM users u WHERE u.id IN @ids AND u.banned_utc IS NULL" + FilterSql(f);
        foreach (var chunk in ids.Distinct().Chunk(1000))
            foreach (var id in await db.QueryAsync<long>(sql, new { ids = chunk, seenSince = f.SeenSince, now, minPlanRank = f.MinPlanRank, claimedCode = f.ExcludeClaimedCodeId }, ct: ct).ConfigureAwait(false))
                result.Add(id);
        return result;
    }

    private static string FilterSql(AudienceFilter f)
    {
        var sql = new StringBuilder();
        if (f.SeenSince is not null)
            sql.Append(" AND u.last_seen_utc >= @seenSince");
        if (f.OwnerOnly)
            sql.Append(" AND EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = u.id AND r.role_key = 'owner')");
        if (f.MinPlanRank is not null)
            sql.Append(
                """
                 AND COALESCE(
                       (SELECT p.plan_rank FROM user_plans up JOIN plans p ON p.id = up.plan_id
                        WHERE up.user_id = u.id AND up.starts_utc <= @now AND (up.ends_utc IS NULL OR up.ends_utc > @now) LIMIT 1),
                       (SELECT p2.plan_rank FROM plans p2 WHERE p2.is_default = 1 LIMIT 1), 0) >= @minPlanRank
                """
            );
        if (f.ExcludeAutoRedeem)
            sql.Append(
                " AND NOT EXISTS (SELECT 1 FROM governor_links gl JOIN gift_code_players gp ON gp.governor_id = gl.governor_id WHERE gl.user_id = u.id AND gp.paused = 0)"
            );
        if (f.ExcludeClaimedCodeId is not null)
            sql.Append(
                " AND NOT EXISTS (SELECT 1 FROM governor_links gl JOIN gift_code_redemptions r ON r.governor_id = gl.governor_id"
                    + " WHERE gl.user_id = u.id AND r.code_id = @claimedCode AND r.status IN ('success','already'))"
            );
        return sql.ToString();
    }

    public async Task<bool> UserExistsAsync(long userId, CancellationToken ct) =>
        await db.ExecuteScalarAsync<long?>("SELECT id FROM users WHERE id = @userId AND banned_utc IS NULL", new { userId }, ct) is not null;

    /// <summary>The user's own switches for one type: (user, channel) to on or off. Only rows the user changed exist.</summary>
    public async Task<IReadOnlyDictionary<(long UserId, string Channel), bool>> PrefsAsync(string typeKey, IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<(long, string), bool>();
        var rows = await db.QueryAsync<(long UserId, string Channel, bool Enabled)>(
            "SELECT user_id AS UserId, channel AS Channel, enabled AS Enabled FROM notification_pref WHERE type_key = @typeKey AND user_id IN @userIds",
            new { typeKey, userIds },
            ct: ct
        );
        return rows.ToDictionary(r => (r.UserId, r.Channel), r => r.Enabled);
    }

    // ---- templates ----

    public async Task<IReadOnlyList<TemplateRow>> TemplatesAsync(CancellationToken ct) =>
        await db.QueryAsync<TemplateRow>("SELECT type_key AS TypeKey, culture AS Culture, title AS Title, body AS Body FROM notification_template", null, ct: ct);

    /// <summary>Saves the owner's text for one type and language; both empty removes the row (the resource text applies again).</summary>
    public async Task SaveTemplateAsync(string typeKey, string culture, string title, string body, DateTime now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))
        {
            await db.ExecuteAsync("DELETE FROM notification_template WHERE type_key = @typeKey AND culture = @culture", new { typeKey, culture }, ct).ConfigureAwait(false);
            return;
        }

        await db
            .ExecuteAsync(
                """
                INSERT INTO notification_template (type_key, culture, title, body, updated_utc) VALUES (@typeKey, @culture, @title, @body, @now)
                ON DUPLICATE KEY UPDATE title = VALUES(title), body = VALUES(body), updated_utc = VALUES(updated_utc)
                """,
                new
                {
                    typeKey,
                    culture,
                    title = title.Trim(),
                    body = body.Trim(),
                    now,
                },
                ct
            )
            .ConfigureAwait(false);
    }

    // ---- admin: send log ----

    private static (string Where, DynamicParameters Args) LogFilter(LogQuery q, DateTime since)
    {
        var where = new StringBuilder("WHERE d.created_utc >= @since");
        var args = new DynamicParameters();
        args.Add("since", since);
        if (q.TypeKey is not null)
        {
            where.Append(" AND m.type_key = @typeKey");
            args.Add("typeKey", q.TypeKey);
        }

        if (q.Channel is not null)
        {
            where.Append(" AND d.channel = @channel");
            args.Add("channel", q.Channel);
        }

        if (q.Status is not null)
        {
            where.Append(" AND d.status = @status");
            args.Add("status", q.Status);
        }

        if (q.UserId is not null)
        {
            where.Append(" AND d.user_id = @userId");
            args.Add("userId", q.UserId);
        }

        return (where.ToString(), args);
    }

    private const string LogColumns =
        "d.id AS Id, d.created_utc AS CreatedUtc, m.type_key AS TypeKey, d.channel AS Channel, d.user_id AS UserId, d.target_id AS TargetId, "
        + "d.status AS Status, d.skip_reason AS SkipReason, d.attempts AS Attempts";

    /// <summary>One keyset page of the send log (newest first) with the filters applied. Never reads the error text or the arguments.</summary>
    public async Task<KeysetPage<LogRow>> LogPageAsync(LogQuery q, DateTime since, KeysetRequest request, CancellationToken ct)
    {
        var (where, args) = LogFilter(q, since);
        var (seek, order) = request.Seek("d.created_utc", "d.id", args);
        args.Add("take", request.Take);
        var sql = new StringBuilder($"SELECT {LogColumns} FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id ").Append(where);
        if (seek is not null)
            sql.Append(" AND ").Append(seek);
        sql.Append($" ORDER BY {order} LIMIT @take");
        var rows = await db.QueryAsync<LogRow>(sql.ToString(), args, readOnly: true, ct: ct).ConfigureAwait(false);
        return request.Finish(rows, r => KeysetCursor.Format(r.CreatedUtc, r.Id));
    }

    /// <summary>The filtered rows for the CSV export, newest first, at most <paramref name="max"/>.</summary>
    public async Task<IReadOnlyList<LogRow>> LogExportAsync(LogQuery q, DateTime since, int max, CancellationToken ct)
    {
        var (where, args) = LogFilter(q, since);
        args.Add("max", max);
        return await db
            .QueryAsync<LogRow>(
                $"SELECT {LogColumns} FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id {where} ORDER BY d.created_utc DESC, d.id DESC LIMIT @max",
                args,
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
    }

    // ---- code-expiring job ----

    /// <summary>
    /// Active codes that end after <paramref name="fromUtc"/> and by <paramref name="toUtc"/> and have no "expiring" message for this lead yet.
    /// A code is only ever in the window of the smallest lead that covers it, so two leads never both fire for the same code at once.
    /// </summary>
    public Task<IReadOnlyList<MissedCode>> CodesExpiringWithoutMessageAsync(DateTime fromUtc, DateTime toUtc, int leadHours, int limit, CancellationToken ct) =>
        db.QueryAsync<MissedCode>(
            """
            SELECT c.id AS CodeId, c.code AS Code, c.expires_utc AS ExpiresUtc
            FROM gift_codes c
            WHERE c.status = 'active' AND c.expires_utc > @fromUtc AND c.expires_utc <= @toUtc
              AND NOT EXISTS (SELECT 1 FROM notification_message m WHERE m.type_key = 'gift.code.expiring' AND m.dedupe_key = CONCAT('code-exp:', c.id, ':', @leadHours))
            ORDER BY c.expires_utc, c.id LIMIT @limit
            """,
            new
            {
                fromUtc,
                toUtc,
                leadHours,
                limit,
            },
            ct: ct
        );

    // ---- admin: channel counts ----

    public async Task<IReadOnlyList<ChannelCounts>> CountsSinceAsync(DateTime since, CancellationToken ct)
    {
        var rows = await db.QueryAsync<(string Channel, string Status, int N)>(
            "SELECT channel AS Channel, status AS Status, COUNT(*) AS N FROM notification_delivery WHERE created_utc >= @since GROUP BY channel, status",
            new { since },
            readOnly: true,
            ct: ct
        );
        return rows
            .GroupBy(r => r.Channel)
            .Select(g =>
                new ChannelCounts(
                    g.Key,
                    g.Where(r => r.Status == "sent").Sum(r => r.N),
                    g.Where(r => r.Status == "failed").Sum(r => r.N),
                    g.Where(r => r.Status == "skipped").Sum(r => r.N),
                    g.Where(r => r.Status is "queued" or "deferred").Sum(r => r.N)
                )
            )
            .ToList();
    }

    /// <summary>The newest failure text of each channel, with when it happened.</summary>
    public async Task<IReadOnlyDictionary<string, (string Error, DateTime Utc)>> LastErrorsAsync(CancellationToken ct)
    {
        var rows = await db.QueryAsync<(string Channel, string Error, DateTime Utc)>(
            "SELECT channel AS Channel, last_error AS Error, created_utc AS Utc FROM notification_delivery WHERE status = 'failed' AND last_error IS NOT NULL ORDER BY id DESC LIMIT 100",
            null,
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Channel).ToDictionary(g => g.Key, g => (g.First().Error, g.First().Utc));
    }

    // ---- retention ----

    public Task<int> DeleteInboxAsync(DateTime cutoff, int limit, CancellationToken ct) =>
        db.ExecuteAsync(
            "DELETE FROM notification_delivery WHERE channel = 'inapp' AND status = 'sent' AND created_utc < @cutoff LIMIT @limit",
            new { cutoff, limit },
            ct
        );

    public Task<int> DeleteLogAsync(DateTime cutoff, int limit, CancellationToken ct) =>
        db.ExecuteAsync(
            "DELETE FROM notification_delivery WHERE NOT (channel = 'inapp' AND status = 'sent') AND status IN ('sent','failed','skipped') AND created_utc < @cutoff LIMIT @limit",
            new { cutoff, limit },
            ct
        );

    /// <summary>Messages whose deliveries are all gone (and that are old enough to be sure), so the dedupe row goes with the last delivery.</summary>
    public Task<int> DeleteOrphanMessagesAsync(DateTime cutoff, int limit, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            DELETE FROM notification_message
            WHERE state IN ('fanned','cancelled') AND created_utc < @cutoff
              AND NOT EXISTS (SELECT 1 FROM notification_delivery d WHERE d.message_id = notification_message.id)
            LIMIT @limit
            """,
            new { cutoff, limit },
            ct
        );

    // ---- reconcile (lost gift-code events) ----

    public Task<IReadOnlyList<MissedCode>> CodesWithoutMessageAsync(DateTime since, DateTime now, int limit, CancellationToken ct) =>
        db.QueryAsync<MissedCode>(
            """
            SELECT c.id AS CodeId, c.code AS Code, c.expires_utc AS ExpiresUtc
            FROM gift_codes c
            WHERE c.status = 'active' AND c.published_utc >= @since AND (c.expires_utc IS NULL OR c.expires_utc > @now)
              AND NOT EXISTS (SELECT 1 FROM notification_message m WHERE m.type_key = 'gift.code.new' AND m.dedupe_key = CONCAT('code:', c.id))
            ORDER BY c.id LIMIT @limit
            """,
            new { since, now, limit },
            ct: ct
        );
}

public sealed class MissedCode
{
    public long CodeId { get; set; }
    public string Code { get; set; } = "";
    public DateTime? ExpiresUtc { get; set; }
}
