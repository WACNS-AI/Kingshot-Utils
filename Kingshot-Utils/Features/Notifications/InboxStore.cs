using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>One inbox entry as stored: the in-app delivery joined with its message. Rendering to text happens in <see cref="InboxService"/>.</summary>
public sealed class InboxRow
{
    public long Id { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReadUtc { get; set; }
    public string TypeKey { get; set; } = "";
    public string DedupeKey { get; set; } = "";
    public string MessageArgs { get; set; } = "{}";
    public string? DeliveryArgs { get; set; }
    public string? Url { get; set; }
    public DateTime? EventUtc { get; set; }
}

/// <summary>A user's own choices apart from the per-type switches (<c>notification_user_settings</c>). A user with no row has the defaults.</summary>
public sealed record UserNotifySettings(bool QuietEnabled, int? QuietStartMin, int? QuietEndMin, bool HideDetails, string ScheduleScope)
{
    public const string ScopeMine = "mine";
    public const string ScopeKingdom = "kingdom";
    public const string ScopeAll = "all";

    public static readonly IReadOnlyList<string> Scopes = [ScopeMine, ScopeKingdom, ScopeAll];

    public static UserNotifySettings Default { get; } = new(false, null, null, false, ScopeMine);
}

/// <summary>All SQL of the user's inbox and alert settings (<c>notification_delivery</c> in-app rows, <c>notification_pref</c>, <c>notification_user_settings</c>).</summary>
public sealed class InboxStore(IMySqlDb db)
{
    private const string Columns =
        "d.id AS Id, d.created_utc AS CreatedUtc, d.read_utc AS ReadUtc, m.type_key AS TypeKey, m.dedupe_key AS DedupeKey, "
        + "m.args AS MessageArgs, d.args AS DeliveryArgs, m.url AS Url, m.event_utc AS EventUtc";

    /// <summary>One keyset page of the user's inbox, newest first: the in-app deliveries that were sent.</summary>
    public async Task<KeysetPage<InboxRow>> PageAsync(long userId, KeysetRequest request, CancellationToken ct)
    {
        var args = new DynamicParameters();
        args.Add("userId", userId);
        var (seek, order) = request.Seek("d.created_utc", "d.id", args);
        args.Add("take", request.Take);
        var sql =
            $"SELECT {Columns} FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id "
            + "WHERE d.user_id = @userId AND d.channel = 'inapp' AND d.status = 'sent'"
            + (seek is null ? "" : " AND " + seek)
            + $" ORDER BY {order} LIMIT @take";
        var rows = await db.QueryAsync<InboxRow>(sql, args, readOnly: true, ct: ct).ConfigureAwait(false);
        return request.Finish(rows, r => KeysetCursor.Format(r.CreatedUtc, r.Id));
    }

    public async Task<int> UnreadCountAsync(long userId, CancellationToken ct) =>
        await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM notification_delivery WHERE user_id = @userId AND channel = 'inapp' AND status = 'sent' AND read_utc IS NULL",
                new { userId },
                ct
            )
            .ConfigureAwait(false);

    /// <summary>The entry (only if it is this user's in-app entry) with the message address it points to, or null.</summary>
    public async Task<InboxRow?> FindAsync(long userId, long id, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync<InboxRow>(
                $"SELECT {Columns} FROM notification_delivery d JOIN notification_message m ON m.id = d.message_id "
                + "WHERE d.id = @id AND d.user_id = @userId AND d.channel = 'inapp' AND d.status = 'sent'",
                new { id, userId },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);

    /// <summary>Marks one entry read (nothing happens for another user's entry or one already read). Returns the rows changed.</summary>
    public Task<int> MarkReadAsync(long userId, long id, DateTime now, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE notification_delivery SET read_utc = @now WHERE id = @id AND user_id = @userId AND channel = 'inapp' AND read_utc IS NULL",
            new { id, userId, now },
            ct
        );

    public Task<int> MarkAllReadAsync(long userId, DateTime now, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE notification_delivery SET read_utc = @now WHERE user_id = @userId AND channel = 'inapp' AND status = 'sent' AND read_utc IS NULL",
            new { userId, now },
            ct
        );

    // ---- the user's choices ----

    /// <summary>The user's own per-type switches: (type, channel) to on or off. Sparse: only what they changed.</summary>
    public async Task<IReadOnlyDictionary<(string TypeKey, string Channel), bool>> PrefsAsync(long userId, CancellationToken ct)
    {
        var rows = await db.QueryAsync<(string TypeKey, string Channel, bool Enabled)>(
                "SELECT type_key AS TypeKey, channel AS Channel, enabled AS Enabled FROM notification_pref WHERE user_id = @userId",
                new { userId },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.ToDictionary(r => (r.TypeKey, r.Channel), r => r.Enabled);
    }

    /// <summary>
    /// Saves the user's switches and settings in ONE transaction, so a failure leaves neither half applied. A cell the user set to its
    /// default is removed (the table stays sparse), the others are written; rows for cells not listed (types the page hid) are left alone.
    /// The quiet times are always written explicitly.
    /// </summary>
    public Task SaveAsync(
        long userId,
        IReadOnlyCollection<(string TypeKey, string Channel, bool Enabled, bool IsDefault)> cells,
        UserNotifySettings s,
        int quietStartMin,
        int quietEndMin,
        DateTime now,
        CancellationToken ct
    ) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                foreach (var (typeKey, channel, enabled, isDefault) in cells)
                {
                    if (isDefault)
                        await conn.ExecuteAsync("DELETE FROM notification_pref WHERE user_id = @userId AND type_key = @typeKey AND channel = @channel", new { userId, typeKey, channel }, tx);
                    else
                        await conn.ExecuteAsync(
                            """
                            INSERT INTO notification_pref (user_id, type_key, channel, enabled) VALUES (@userId, @typeKey, @channel, @enabled)
                            ON DUPLICATE KEY UPDATE enabled = VALUES(enabled)
                            """,
                            new { userId, typeKey, channel, enabled },
                            tx
                        );
                }

                await conn.ExecuteAsync(
                    """
                    INSERT INTO notification_user_settings (user_id, quiet_enabled, quiet_start_min, quiet_end_min, hide_details, schedule_scope, updated_utc)
                    VALUES (@userId, @quiet, @start, @end, @hide, @scope, @now)
                    ON DUPLICATE KEY UPDATE quiet_enabled = VALUES(quiet_enabled), quiet_start_min = VALUES(quiet_start_min), quiet_end_min = VALUES(quiet_end_min),
                        hide_details = VALUES(hide_details), schedule_scope = VALUES(schedule_scope), updated_utc = VALUES(updated_utc)
                    """,
                    new
                    {
                        userId,
                        quiet = s.QuietEnabled,
                        start = quietStartMin,
                        end = quietEndMin,
                        hide = s.HideDetails,
                        scope = s.ScheduleScope,
                        now,
                    },
                    tx
                );
            },
            ct
        );

    public async Task<UserNotifySettings> SettingsAsync(long userId, CancellationToken ct)
    {
        var row = await db.QuerySingleOrDefaultAsync<SettingsRow>(
                "SELECT quiet_enabled AS QuietEnabled, quiet_start_min AS QuietStartMin, quiet_end_min AS QuietEndMin, hide_details AS HideDetails, schedule_scope AS ScheduleScope "
                + "FROM notification_user_settings WHERE user_id = @userId",
                new { userId },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return row is null ? UserNotifySettings.Default : new UserNotifySettings(row.QuietEnabled, row.QuietStartMin, row.QuietEndMin, row.HideDetails, row.ScheduleScope);
    }


    private sealed class SettingsRow
    {
        public bool QuietEnabled { get; set; }
        public int QuietStartMin { get; set; }
        public int QuietEndMin { get; set; }
        public bool HideDetails { get; set; }
        public string ScheduleScope { get; set; } = UserNotifySettings.ScopeMine;
    }
}
