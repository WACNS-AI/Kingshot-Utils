using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using MySqlConnector;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>The three mapping tables: the owner's mappings, the names that matched none, and the once-only markers of the reminders.</summary>
public sealed class ScheduleMappingStore(IMySqlDb db, TimeProvider time)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class MappingRow
    {
        public long Id { get; set; }
        public string MatchKind { get; set; } = "exact";
        public string Pattern { get; set; } = "";
        public string? Category { get; set; }
        public long EventTypeId { get; set; }
        public bool CreateEvent { get; set; }
        public bool CreateHunt { get; set; }
        public int? LeadMinutes { get; set; }
        public bool Enabled { get; set; }
        public int SortOrder { get; set; }

        public ScheduleMapping ToMapping() =>
            new(
                Id,
                MatchKind switch
                {
                    "contains" => MappingMatchKind.Contains,
                    "regex" => MappingMatchKind.Regex,
                    _ => MappingMatchKind.Exact,
                },
                Pattern,
                Category,
                EventTypeId,
                CreateEvent,
                CreateHunt,
                LeadMinutes,
                Enabled,
                SortOrder
            );
    }

    private sealed class UnmappedRow
    {
        public string NameKey { get; set; } = "";
        public int Kid { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public int SeenCount { get; set; }
    }

    private const string MappingColumns =
        "id AS Id, match_kind AS MatchKind, pattern AS Pattern, category AS Category, event_type_id AS EventTypeId, create_event AS CreateEvent, "
        + "create_hunt AS CreateHunt, lead_minutes AS LeadMinutes, enabled AS Enabled, sort_order AS SortOrder";

    private static string KindText(MappingMatchKind k) =>
        k switch
        {
            MappingMatchKind.Contains => "contains",
            MappingMatchKind.Regex => "regex",
            _ => "exact",
        };

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    // ------------------------------------------------------------ mappings --

    public async Task<IReadOnlyList<ScheduleMapping>> AllAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<MappingRow>($"SELECT {MappingColumns} FROM schedule_mappings ORDER BY sort_order, id", ct: ct)).Select(r => r.ToMapping()).ToList();

    public async Task<IReadOnlyList<ScheduleMapping>> EnabledAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<MappingRow>($"SELECT {MappingColumns} FROM schedule_mappings WHERE enabled = TRUE ORDER BY sort_order, id", ct: ct))
            .Select(r => r.ToMapping())
            .ToList();

    public async Task<ScheduleMapping?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<MappingRow>($"SELECT {MappingColumns} FROM schedule_mappings WHERE id = @id", new { id }, ct: ct))?.ToMapping();

    /// <summary>Adds the mapping last in the order and returns its id; null when the event type does not exist.</summary>
    public async Task<long?> AddAsync(ScheduleMapping m, CancellationToken ct = default)
    {
        try
        {
            return await db.ExecuteScalarAsync<long>(
                """
                INSERT INTO schedule_mappings (match_kind, pattern, category, event_type_id, create_event, create_hunt, lead_minutes, enabled, sort_order, created_utc, updated_utc)
                SELECT @kind, @pattern, @category, @typeId, @createEvent, @createHunt, @lead, @enabled, COALESCE(MAX(sort_order), 0) + 10, @now, @now FROM schedule_mappings;
                SELECT LAST_INSERT_ID();
                """,
                Args(m),
                ct
            );
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.NoReferencedRow2)
        {
            return null;
        }
    }

    public async Task<bool> UpdateAsync(ScheduleMapping m, CancellationToken ct = default)
    {
        try
        {
            return await db.ExecuteAsync(
                """
                UPDATE schedule_mappings SET match_kind = @kind, pattern = @pattern, category = @category, event_type_id = @typeId,
                    create_event = @createEvent, create_hunt = @createHunt, lead_minutes = @lead, enabled = @enabled, updated_utc = @now
                WHERE id = @id
                """,
                Args(m),
                ct
            ) > 0;
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.NoReferencedRow2)
        {
            return false;
        }
    }

    public async Task<bool> SetEnabledAsync(long id, bool enabled, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE schedule_mappings SET enabled = @enabled, updated_utc = @now WHERE id = @id", new { id, enabled, now = Now }, ct) > 0;

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM schedule_mappings WHERE id = @id", new { id }, ct) > 0;

    /// <summary>Moves a mapping one place up (<paramref name="delta"/> -1) or down (+1) in the order; false at the end of the list or when it is gone.</summary>
    public async Task<bool> MoveAsync(long id, int delta, CancellationToken ct = default)
    {
        var all = (await AllAsync(ct)).ToList();
        var at = all.FindIndex(m => m.Id == id);
        var to = at + Math.Sign(delta);
        if (at < 0 || to < 0 || to >= all.Count)
            return false;
        (all[at], all[to]) = (all[to], all[at]);
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                for (var i = 0; i < all.Count; i++)
                {
                    await using var cmd = new MySqlCommand("UPDATE schedule_mappings SET sort_order = @order WHERE id = @id AND sort_order <> @order", conn, tx);
                    cmd.Parameters.AddWithValue("@order", (i + 1) * 10);
                    cmd.Parameters.AddWithValue("@id", all[i].Id);
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            },
            ct
        );
        return true;
    }

    private object Args(ScheduleMapping m) =>
        new
        {
            id = m.Id,
            kind = KindText(m.MatchKind),
            pattern = m.Pattern.Trim(),
            category = string.IsNullOrWhiteSpace(m.Category) ? null : m.Category.Trim(),
            typeId = m.EventTypeId,
            createEvent = m.CreateEvent,
            createHunt = m.CreateHunt,
            lead = m.LeadMinutes,
            enabled = m.Enabled,
            now = Now,
        };

    // ------------------------------------------------------------ unmapped --

    /// <summary>Notes that a name matched no mapping this run. True the first time the name is seen for the kingdom; after that its count and last-seen time grow.</summary>
    public async Task<bool> RecordUnmappedAsync(string nameKey, int kid, CancellationToken ct = default)
    {
        var now = Now;
        var added = await db.ExecuteAsync(
            "INSERT IGNORE INTO schedule_unmapped (name_key, kid, first_seen_utc, last_seen_utc, seen_count) VALUES (@nameKey, @kid, @now, @now, 1)",
            new { nameKey, kid, now },
            ct
        );
        if (added > 0)
            return true;
        await db.ExecuteAsync(
            "UPDATE schedule_unmapped SET last_seen_utc = @now, seen_count = seen_count + 1 WHERE name_key = @nameKey AND kid = @kid",
            new { nameKey, kid, now },
            ct
        );
        return false;
    }

    /// <summary>A name that now has a mapping leaves the list.</summary>
    public Task<int> ForgetUnmappedAsync(string nameKey, int kid, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM schedule_unmapped WHERE name_key = @nameKey AND kid = @kid", new { nameKey, kid }, ct);

    public async Task<bool> DismissAsync(string nameKey, int kid, bool dismissed, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE schedule_unmapped SET dismissed = @dismissed WHERE name_key = @nameKey AND kid = @kid", new { nameKey, kid, dismissed }, ct) > 0;

    /// <summary>Names seen since <paramref name="sinceUtc"/>, not dismissed, most recently seen first. Names a mapping matches are the caller's to filter.</summary>
    public async Task<IReadOnlyList<UnmappedEvent>> UnmappedSinceAsync(DateTime sinceUtc, CancellationToken ct = default) =>
        (
            await db.QueryAsync<UnmappedRow>(
                "SELECT name_key AS NameKey, kid AS Kid, first_seen_utc AS FirstSeenUtc, last_seen_utc AS LastSeenUtc, seen_count AS SeenCount "
                    + "FROM schedule_unmapped WHERE dismissed = FALSE AND last_seen_utc >= @sinceUtc ORDER BY last_seen_utc DESC, name_key",
                new { sinceUtc },
                ct: ct
            )
        )
            .Select(r => new UnmappedEvent(r.NameKey, r.Kid, Utc(r.FirstSeenUtc), Utc(r.LastSeenUtc), r.SeenCount))
            .ToList();

    public async Task<int> PruneUnmappedAsync(DateTime olderThanUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM schedule_unmapped WHERE last_seen_utc < @olderThanUtc", new { olderThanUtc }, ct);

    // ----------------------------------------------------------- reminders --

    /// <summary>Claims the reminder of an item at a lead; true for the one caller that wrote the marker, so it is raised once.</summary>
    public async Task<bool> TryMarkReminderAsync(string itemKey, int leadMinutes, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "INSERT IGNORE INTO schedule_reminders_sent (item_key, lead_minutes, sent_utc) VALUES (@itemKey, @leadMinutes, @now)",
            new { itemKey, leadMinutes, now = Now },
            ct
        ) > 0;

    public async Task<int> PruneRemindersAsync(DateTime olderThanUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM schedule_reminders_sent WHERE sent_utc < @olderThanUtc", new { olderThanUtc }, ct);
}
