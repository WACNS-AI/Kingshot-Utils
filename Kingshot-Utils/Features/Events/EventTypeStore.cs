using System.Text.Encodings.Web;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Schedule;

namespace Kingshot_Utils.Features.Events;

/// <summary>The owner's event types. Four are seeded by migration 0024; the owner edits, adds, disables and removes them.</summary>
public sealed class EventTypeStore(IMySqlDb db, TimeProvider time)
{
    public const int MaxSlug = 40;
    public const int MaxName = 60;
    public const int MaxDescription = 500;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public long Id { get; set; }
        public string Slug { get; set; } = "";
        public string Names { get; set; } = "{}";
        public string? Descriptions { get; set; }
        public bool Enabled { get; set; }
        public int SortOrder { get; set; }
        public bool HasTeams { get; set; }
        public int Teams { get; set; }
        public int RowsPerTeam { get; set; }
        public int RowSize { get; set; }
        public int MaxSignups { get; set; }
        public int DeadlineMinutes { get; set; }
        public int DurationMinutes { get; set; }
        public bool AskAvailability { get; set; }
        public bool AskTroopType { get; set; }
        public bool AskTroopTier { get; set; }
        public int TroopTierMax { get; set; }
        public bool AskTruegold { get; set; }
        public int TruegoldMax { get; set; }
        public bool AskNote { get; set; }
        public int? RepeatEveryDays { get; set; }
        public DateTime? RepeatFirstUtc { get; set; }
        public string RecurKind { get; set; } = "none";
        public int? RecurEvery { get; set; }
        public int? RecurDow { get; set; }
        public int? RecurDom { get; set; }
        public TimeSpan? RecurLocalTime { get; set; }
        public string RecurZone { get; set; } = Recurrence.Utc;
        public DateTime? RecurStart { get; set; }
        public DateTime? RecurEnd { get; set; }
        public bool WaitlistEnabled { get; set; }
        public int WaitlistMax { get; set; }

        public EventType ToType() =>
            new(
                Id,
                Slug,
                Texts(Names),
                Texts(Descriptions),
                Enabled,
                SortOrder,
                HasTeams,
                Teams,
                RowsPerTeam,
                RowSize,
                MaxSignups,
                DeadlineMinutes,
                DurationMinutes,
                AskAvailability,
                AskTroopType,
                AskTroopTier,
                TroopTierMax,
                AskTruegold,
                TruegoldMax,
                AskNote,
                ToRecurrence(),
                WaitlistEnabled,
                WaitlistMax
            );

        private Recurrence? ToRecurrence()
        {
            var kind = RecurKind switch
            {
                "every_n_days" => RecurrenceKind.EveryNDays,
                "weekly" => RecurrenceKind.Weekly,
                "monthly" => RecurrenceKind.Monthly,
                _ => (RecurrenceKind?)null,
            };
            if (kind is null || RecurEvery is not { } every || RecurLocalTime is not { } time || RecurStart is not { } start)
                return null;
            return new Recurrence(
                kind.Value,
                every,
                (byte)(RecurDow ?? 0),
                RecurDom,
                TimeOnly.FromTimeSpan(time),
                RecurZone,
                DateOnly.FromDateTime(start),
                RecurEnd is { } end ? DateOnly.FromDateTime(end) : null
            );
        }
    }

    private static IReadOnlyDictionary<string, string> Texts(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    private static string ToJson(IReadOnlyDictionary<string, string> texts) =>
        JsonSerializer.Serialize(
            texts.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value.Trim()),
            Json
        );

    private const string Columns =
        "id AS Id, slug AS Slug, names AS Names, descriptions AS Descriptions, enabled AS Enabled, sort_order AS SortOrder, "
        + "has_teams AS HasTeams, teams AS Teams, rows_per_team AS RowsPerTeam, row_size AS RowSize, max_signups AS MaxSignups, "
        + "deadline_minutes AS DeadlineMinutes, duration_minutes AS DurationMinutes, ask_availability AS AskAvailability, "
        + "ask_troop_type AS AskTroopType, ask_troop_tier AS AskTroopTier, troop_tier_max AS TroopTierMax, "
        + "ask_truegold AS AskTruegold, truegold_max AS TruegoldMax, ask_note AS AskNote, "
        + "repeat_every_days AS RepeatEveryDays, repeat_first_utc AS RepeatFirstUtc, recur_kind AS RecurKind, recur_every AS RecurEvery, "
        + "recur_dow AS RecurDow, recur_dom AS RecurDom, recur_local_time AS RecurLocalTime, recur_zone AS RecurZone, "
        + "recur_start AS RecurStart, recur_end AS RecurEnd, waitlist_enabled AS WaitlistEnabled, waitlist_max AS WaitlistMax";

    public async Task<IReadOnlyList<EventType>> AllAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<Row>($"SELECT {Columns} FROM event_types ORDER BY sort_order, id", ct: ct)).Select(r => r.ToType()).ToList();

    public async Task<EventType?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM event_types WHERE id = @id", new { id }, ct: ct))?.ToType();

    public async Task<EventType?> FindBySlugAsync(string slug, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM event_types WHERE slug = @slug", new { slug }, ct: ct))?.ToType();

    private static string KindName(RecurrenceKind? kind) =>
        kind switch
        {
            RecurrenceKind.EveryNDays => "every_n_days",
            RecurrenceKind.Weekly => "weekly",
            RecurrenceKind.Monthly => "monthly",
            _ => "none",
        };

    private static object Params(EventType t, DateTime now) =>
        new
        {
            t.Id,
            t.Slug,
            names = ToJson(t.Names),
            descriptions = ToJson(t.Descriptions),
            t.Enabled,
            t.SortOrder,
            t.HasTeams,
            t.Teams,
            t.RowsPerTeam,
            t.RowSize,
            t.MaxSignups,
            t.DeadlineMinutes,
            t.DurationMinutes,
            t.AskAvailability,
            t.AskTroopType,
            t.AskTroopTier,
            t.TroopTierMax,
            t.AskTruegold,
            t.TruegoldMax,
            t.AskNote,
            // The legacy columns are still written (for the old shape only) so an old node during a rolling deploy reads the same rule.
            every = t.Repeat?.EveryDays,
            first = t.Repeat?.FirstUtc,
            recurKind = KindName(t.Recurrence?.Kind),
            recurEvery = t.Recurrence?.Every,
            recurDow = t.Recurrence is { Kind: RecurrenceKind.Weekly } w ? (int?)w.DaysOfWeek : null,
            recurDom = t.Recurrence is { Kind: RecurrenceKind.Monthly } m ? m.DayOfMonth : null,
            recurTime = t.Recurrence?.LocalTime.ToTimeSpan(),
            recurZone = t.Recurrence?.ZoneId ?? Recurrence.Utc,
            recurStart = t.Recurrence?.StartDate.ToDateTime(TimeOnly.MinValue),
            recurEnd = t.Recurrence?.EndDate?.ToDateTime(TimeOnly.MinValue),
            t.WaitlistEnabled,
            t.WaitlistMax,
            now,
        };

    /// <summary>Adds a type and returns its id, or null when the slug is taken.</summary>
    public async Task<long?> AddAsync(EventType t, CancellationToken ct = default)
    {
        if (await FindBySlugAsync(t.Slug, ct) is not null)
            return null;
        await db.ExecuteAsync(
            """
            INSERT INTO event_types (slug, names, descriptions, enabled, sort_order, has_teams, teams, rows_per_team, row_size,
              max_signups, deadline_minutes, duration_minutes, ask_availability, ask_troop_type, ask_troop_tier, troop_tier_max,
              ask_truegold, truegold_max, ask_note, repeat_every_days, repeat_first_utc, recur_kind, recur_every, recur_dow, recur_dom,
              recur_local_time, recur_zone, recur_start, recur_end, waitlist_enabled, waitlist_max, created_utc, updated_utc)
            VALUES (@Slug, @names, @descriptions, @Enabled, @SortOrder, @HasTeams, @Teams, @RowsPerTeam, @RowSize,
              @MaxSignups, @DeadlineMinutes, @DurationMinutes, @AskAvailability, @AskTroopType, @AskTroopTier, @TroopTierMax,
              @AskTruegold, @TruegoldMax, @AskNote, @every, @first, @recurKind, @recurEvery, @recurDow, @recurDom,
              @recurTime, @recurZone, @recurStart, @recurEnd, @WaitlistEnabled, @WaitlistMax, @now, @now)
            """,
            Params(t, Now),
            ct
        );
        return (await FindBySlugAsync(t.Slug, ct))?.Id;
    }

    /// <summary>Saves every field of an existing type. False when it does not exist or the slug belongs to another type.</summary>
    public async Task<bool> SaveAsync(EventType t, CancellationToken ct = default)
    {
        if (await FindBySlugAsync(t.Slug, ct) is { } other && other.Id != t.Id)
            return false;
        return await db.ExecuteAsync(
                """
                UPDATE event_types SET slug = @Slug, names = @names, descriptions = @descriptions, enabled = @Enabled,
                  sort_order = @SortOrder, has_teams = @HasTeams, teams = @Teams, rows_per_team = @RowsPerTeam, row_size = @RowSize,
                  max_signups = @MaxSignups, deadline_minutes = @DeadlineMinutes, duration_minutes = @DurationMinutes,
                  ask_availability = @AskAvailability, ask_troop_type = @AskTroopType, ask_troop_tier = @AskTroopTier,
                  troop_tier_max = @TroopTierMax, ask_truegold = @AskTruegold, truegold_max = @TruegoldMax, ask_note = @AskNote,
                  repeat_every_days = @every, repeat_first_utc = @first, recur_kind = @recurKind, recur_every = @recurEvery,
                  recur_dow = @recurDow, recur_dom = @recurDom, recur_local_time = @recurTime, recur_zone = @recurZone,
                  recur_start = @recurStart, recur_end = @recurEnd, waitlist_enabled = @WaitlistEnabled, waitlist_max = @WaitlistMax, updated_utc = @now
                WHERE id = @Id
                """,
                Params(t, Now),
                ct
            ) > 0;
    }

    /// <summary>Removes a type that has no events. False when it has events (disable it instead) or does not exist.</summary>
    public async Task<bool> RemoveAsync(long id, CancellationToken ct = default)
    {
        if (await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM events WHERE type_id = @id", new { id }, ct) > 0)
            return false;
        return await db.ExecuteAsync("DELETE FROM event_types WHERE id = @id", new { id }, ct) > 0;
    }
}
