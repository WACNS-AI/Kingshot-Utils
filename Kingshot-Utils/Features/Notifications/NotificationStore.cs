using System.Text;
using Dapper;
using Kingshot_Utils.Data;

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
public sealed record AudienceFilter(DateTime? SeenSince, bool OwnerOnly, int? MinPlanRank, bool ExcludeAutoRedeem);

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

    public Task<IReadOnlyList<DueDelivery>> DueAsync(DateTime now, int limit, CancellationToken ct) =>
        db.QueryAsync<DueDelivery>(
            $"""
            SELECT d.id, d.message_id, d.channel, d.user_id, d.target_id, d.args AS delivery_args, d.subject_governor_id, d.status, d.priority, d.attempts,
                   d.deliver_after_utc, m.type_key, m.dedupe_key, m.args AS message_args, m.url, m.event_utc, m.expires_utc
            FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id
            WHERE d.status IN ({OpenStatuses}) AND d.deliver_after_utc <= @now
            ORDER BY d.priority DESC, d.id LIMIT @limit
            """,
            new { now, limit },
            ct: ct
        );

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
        sql.Append(" ORDER BY u.id LIMIT @limit");
        return db.QueryAsync<long>(sql.ToString(), new { afterId, limit, seenSince = f.SeenSince, now, minPlanRank = f.MinPlanRank }, ct: ct);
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
