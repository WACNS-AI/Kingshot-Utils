using System.Security.Cryptography;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Paging;
using MySqlConnector;

namespace Kingshot_Utils.Features.Events;

public enum EventOrigin
{
    Owner,
    Rule,
    Api,
}

/// <summary>One event: an instance of a type at a time, with its own sign-up code.</summary>
public sealed record EventInstance(
    long Id,
    string Code,
    long TypeId,
    DateTime StartsUtc,
    DateTime DeadlineUtc,
    DateTime EndsUtc,
    string? Note,
    bool FromRule,
    bool Cancelled,
    bool Closed,
    DateTime? RemindedUtc,
    DateTime? LineupPublishedUtc,
    DateTime? LineupUpdatedUtc
)
{
    /// <summary>Sign-ups are taken until the deadline, unless the owner closed or cancelled the event.</summary>
    public bool IsOpen(DateTime now) => !Cancelled && !Closed && now < DeadlineUtc;

    public bool IsOver(DateTime now) => now >= EndsUtc;

    /// <summary>Who made the event: the owner by hand, a repeat rule, or the game calendar (the API-event mapping job).</summary>
    public EventOrigin Origin { get; init; } = EventOrigin.Owner;

    /// <summary>The normalized API event name and kingdom this event was made from or adopted for; null when it has no link.</summary>
    public string? ApiNameKey { get; init; }

    public int? ApiKid { get; init; }

    /// <summary>This event's own reminder lead in minutes; null means the site setting.</summary>
    public int? ReminderMinutes { get; init; }
}

/// <summary>
/// An event was created (by the owner or by a repeat rule) and takes sign-ups. <paramref name="FromRule"/> is true for one a repeat rule made,
/// which the "new event" alert leaves out unless the owner asks for it.
/// </summary>
public sealed record EventScheduled(long EventId, string Code, long TypeId, string TypeSlug, DateTime StartsUtc, DateTime OccurredUtc, bool FromRule = false)
    : IDomainEvent;

/// <summary>An event starts within the owner's reminder window. Raised once per event; push delivery comes later.</summary>
public sealed record EventStartingSoon(long EventId, string Code, long TypeId, string TypeSlug, DateTime StartsUtc, DateTime OccurredUtc)
    : IDomainEvent;

public sealed class EventStore(IMySqlDb db, IDomainEventPublisher events, TimeProvider time)
{
    public const int MaxNote = 500;
    public const int CodeLength = 10;

    // No 0/O, 1/l/I: codes are read aloud and typed from screenshots.
    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public long Id { get; set; }
        public string Code { get; set; } = "";
        public long TypeId { get; set; }
        public DateTime StartsUtc { get; set; }
        public DateTime DeadlineUtc { get; set; }
        public DateTime EndsUtc { get; set; }
        public string? Note { get; set; }
        public bool FromRule { get; set; }
        public bool Cancelled { get; set; }
        public bool Closed { get; set; }
        public DateTime? RemindedUtc { get; set; }
        public DateTime? LineupPublishedUtc { get; set; }
        public DateTime? LineupUpdatedUtc { get; set; }
        public string? Origin { get; set; }
        public string? ApiNameKey { get; set; }
        public int? ApiKid { get; set; }
        public int? ReminderMinutes { get; set; }

        public EventInstance ToEvent() =>
            new(
                Id,
                Code,
                TypeId,
                Utc(StartsUtc),
                Utc(DeadlineUtc),
                Utc(EndsUtc),
                Note,
                FromRule,
                Cancelled,
                Closed,
                Utc(RemindedUtc),
                Utc(LineupPublishedUtc),
                Utc(LineupUpdatedUtc)
            )
            {
                Origin = Origin switch
                {
                    "rule" => EventOrigin.Rule,
                    "api" => EventOrigin.Api,
                    _ => EventOrigin.Owner,
                },
                ApiNameKey = ApiNameKey,
                ApiKid = ApiKid,
                ReminderMinutes = ReminderMinutes,
            };
    }

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static DateTime? Utc(DateTime? d) => d is { } v ? Utc(v) : null;

    private const string Columns =
        "id AS Id, code AS Code, type_id AS TypeId, starts_utc AS StartsUtc, deadline_utc AS DeadlineUtc, ends_utc AS EndsUtc, "
        + "note AS Note, from_rule AS FromRule, cancelled AS Cancelled, closed AS Closed, reminded_utc AS RemindedUtc, "
        + "lineup_published_utc AS LineupPublishedUtc, lineup_updated_utc AS LineupUpdatedUtc, "
        + "origin AS Origin, api_name_key AS ApiNameKey, api_kid AS ApiKid, reminder_minutes AS ReminderMinutes";

    public static string NewCode() => RandomNumberGenerator.GetString(Alphabet, CodeLength);

    /// <summary>
    /// Creates an event of <paramref name="type"/> starting at <paramref name="startsUtc"/>: the deadline and end follow
    /// from the type. Returns null when that type already has an event at that time (a repeat rule run twice, say).
    /// </summary>
    public async Task<EventInstance?> CreateAsync(
        EventType type,
        DateTime startsUtc,
        string? note,
        bool fromRule,
        CancellationToken ct = default
    )
    {
        startsUtc = Utc(startsUtc);
        var code = NewCode();
        try
        {
            var added = await db.ExecuteAsync(
                """
                INSERT IGNORE INTO events (code, type_id, starts_utc, deadline_utc, ends_utc, note, from_rule, origin, created_utc)
                VALUES (@code, @typeId, @starts, @deadline, @ends, @note, @fromRule, @origin, @now)
                """,
                new
                {
                    code,
                    typeId = type.Id,
                    starts = startsUtc,
                    deadline = startsUtc.AddMinutes(-Math.Max(0, type.DeadlineMinutes)),
                    ends = startsUtc.AddMinutes(Math.Max(1, type.DurationMinutes)),
                    note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                    fromRule,
                    origin = fromRule ? "rule" : "owner",
                    now = Now,
                },
                ct
            );
            if (added == 0)
                return null;
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return null;
        }

        var created = await GetByCodeAsync(code, ct);
        if (created is not null)
            await events.PublishAsync(new EventScheduled(created.Id, created.Code, type.Id, type.Slug, created.StartsUtc, Now, created.FromRule), ct);
        return created;
    }

    /// <summary>
    /// Creates the event the API-event mapping makes for a game-calendar occurrence: origin <c>api</c>, remembering the normalized name and kingdom
    /// it came from, with the mapping's own reminder lead and the times the caller worked out. Null when the type already has an event at that start.
    /// </summary>
    public async Task<EventInstance?> CreateMappedAsync(
        EventType type,
        DateTime startsUtc,
        DateTime deadlineUtc,
        DateTime endsUtc,
        string apiNameKey,
        int apiKid,
        int? reminderMinutes,
        CancellationToken ct = default
    )
    {
        startsUtc = Utc(startsUtc);
        var code = NewCode();
        try
        {
            var added = await db.ExecuteAsync(
                """
                INSERT IGNORE INTO events (code, type_id, starts_utc, deadline_utc, ends_utc, from_rule, origin, api_name_key, api_kid, reminder_minutes, created_utc)
                VALUES (@code, @typeId, @starts, @deadline, @ends, FALSE, 'api', @apiNameKey, @apiKid, @reminderMinutes, @now)
                """,
                new
                {
                    code,
                    typeId = type.Id,
                    starts = startsUtc,
                    deadline = Utc(deadlineUtc),
                    ends = Utc(endsUtc),
                    apiNameKey,
                    apiKid,
                    reminderMinutes,
                    now = Now,
                },
                ct
            );
            if (added == 0)
                return null;
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return null;
        }

        var created = await GetByCodeAsync(code, ct);
        if (created is not null)
            await events.PublishAsync(new EventScheduled(created.Id, created.Code, type.Id, type.Slug, created.StartsUtc, Now), ct);
        return created;
    }

    /// <summary>
    /// The not-cancelled events linked to this game name and kingdom that start in the window, by start: the ones the mapping made, and the ones
    /// it adopted or the owner has edited since (only <c>origin = 'api'</c> ones are ever moved).
    /// </summary>
    public async Task<IReadOnlyList<EventInstance>> MappedForNameAsync(int kid, string nameKey, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE api_kid = @kid AND api_name_key = @nameKey AND cancelled = FALSE "
                    + "AND starts_utc >= @fromUtc AND starts_utc < @toUtc ORDER BY starts_utc, id",
                new
                {
                    kid,
                    nameKey,
                    fromUtc,
                    toUtc,
                },
                ct: ct
            )
        )
            .Select(r => r.ToEvent())
            .ToList();

    /// <summary>
    /// Events of the type, cancelled ones too, with no game name linked yet, that start within <paramref name="toleranceMinutes"/> of
    /// <paramref name="startsUtc"/>: what the mapping may adopt. Nearest first.
    /// </summary>
    public async Task<IReadOnlyList<EventInstance>> UnlinkedNearAsync(long typeId, DateTime startsUtc, int toleranceMinutes, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE type_id = @typeId AND api_name_key IS NULL "
                    + "AND starts_utc >= DATE_SUB(@startsUtc, INTERVAL @toleranceMinutes MINUTE) AND starts_utc <= DATE_ADD(@startsUtc, INTERVAL @toleranceMinutes MINUTE) "
                    + "ORDER BY ABS(TIMESTAMPDIFF(SECOND, starts_utc, @startsUtc)), id",
                new
                {
                    typeId,
                    startsUtc = Utc(startsUtc),
                    toleranceMinutes,
                },
                ct: ct
            )
        )
            .Select(r => r.ToEvent())
            .ToList();

    /// <summary>
    /// Links an existing event to a game name and kingdom (its origin stays), and gives it the mapping's reminder lead when there is one.
    /// False when it is gone or already linked.
    /// </summary>
    public async Task<bool> AdoptAsync(long id, string apiNameKey, int apiKid, int? reminderMinutes, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE events SET api_name_key = @apiNameKey, api_kid = @apiKid, reminder_minutes = COALESCE(@reminderMinutes, reminder_minutes) WHERE id = @id AND api_name_key IS NULL",
            new
            {
                id,
                apiNameKey,
                apiKid,
                reminderMinutes,
            },
            ct
        ) > 0;

    public enum MoveOutcome
    {
        Moved,

        /// <summary>The type already has an event at the new start (<c>ux_events_type_start</c>); nothing changed.</summary>
        Conflict,

        /// <summary>The event is gone, cancelled, or no longer owned by the mapping.</summary>
        Gone,
    }

    /// <summary>Moves an event the mapping owns (origin <c>api</c>, not cancelled) to a new start; its reminder is armed again.</summary>
    public async Task<MoveOutcome> MoveMappedAsync(long id, DateTime startsUtc, DateTime deadlineUtc, DateTime endsUtc, CancellationToken ct = default)
    {
        try
        {
            return await db.ExecuteAsync(
                "UPDATE events SET starts_utc = @startsUtc, deadline_utc = @deadlineUtc, ends_utc = @endsUtc, reminded_utc = NULL "
                    + "WHERE id = @id AND origin = 'api' AND cancelled = FALSE",
                new
                {
                    id,
                    startsUtc = Utc(startsUtc),
                    deadlineUtc = Utc(deadlineUtc),
                    endsUtc = Utc(endsUtc),
                },
                ct
            ) > 0
                ? MoveOutcome.Moved
                : MoveOutcome.Gone;
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return MoveOutcome.Conflict;
        }
    }

    public async Task<EventInstance?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM events WHERE id = @id", new { id }, ct: ct))?.ToEvent();

    /// <summary>The events with these IDs, in no particular order. No query for no IDs.</summary>
    public async Task<IReadOnlyList<EventInstance>> GetManyAsync(IEnumerable<long> ids, CancellationToken ct = default)
    {
        var distinct = ids.Distinct().ToArray();
        if (distinct.Length == 0)
            return [];
        return (await db.QueryAsync<Row>($"SELECT {Columns} FROM events WHERE id IN @distinct", new { distinct }, ct: ct)).Select(r => r.ToEvent()).ToList();
    }

    public async Task<EventInstance?> GetByCodeAsync(string? code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length != CodeLength)
            return null;
        return (
            await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM events WHERE code = @code", new { code }, ct: ct)
        )?.ToEvent();
    }

    /// <summary>Events not cancelled that have not ended by <paramref name="fromUtc"/> and start before <paramref name="toUtc"/>.</summary>
    public async Task<IReadOnlyList<EventInstance>> UpcomingAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE cancelled = FALSE AND ends_utc > @fromUtc AND starts_utc < @toUtc ORDER BY starts_utc, id",
                new { fromUtc, toUtc },
                ct: ct
            )
        )
            .Select(r => r.ToEvent())
            .ToList();

    /// <summary>Like <see cref="UpcomingAsync(DateTime, DateTime, CancellationToken)"/>, at most <paramref name="limit"/> events.</summary>
    public async Task<IReadOnlyList<EventInstance>> UpcomingAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int limit,
        CancellationToken ct = default
    ) => (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE cancelled = FALSE AND ends_utc > @fromUtc AND starts_utc < @toUtc ORDER BY starts_utc, id LIMIT @limit",
                new
                {
                    fromUtc,
                    toUtc,
                    limit,
                },
                ct: ct
            )
        ).Select(r => r.ToEvent()).ToList();

    /// <summary>
    /// The events overlapping [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) for the schedule, by start, at most <paramref name="limit"/>.
    /// Cancelled ones only when <paramref name="includeCancelled"/> (the schedule marks them <c>Cancelled</c>).
    /// </summary>
    public async Task<IReadOnlyList<EventInstance>> ScheduleRowsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        bool includeCancelled,
        int limit,
        CancellationToken ct = default
    ) => (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE (cancelled = FALSE OR @includeCancelled) AND ends_utc > @fromUtc AND starts_utc < @toUtc ORDER BY starts_utc, id LIMIT @limit",
                new
                {
                    fromUtc,
                    toUtc,
                    includeCancelled,
                    limit,
                },
                ct: ct
            )
        ).Select(r => r.ToEvent()).ToList();

    public Task<IReadOnlyList<(long TypeId, DateTime StartsUtc)>> CancelledStartsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken ct
    ) =>
        db.QueryAsync<(long TypeId, DateTime StartsUtc)>(
            "SELECT type_id, starts_utc FROM events WHERE cancelled = TRUE AND starts_utc >= @fromUtc AND starts_utc < @toUtc",
            new { fromUtc, toUtc },
            ct: ct
        );

    /// <summary>One page of <see cref="UpcomingAsync(DateTime, DateTime, CancellationToken)"/>, soonest first, with the total.</summary>
    public async Task<Paged<EventInstance>> UpcomingPageAsync(
        DateTime fromUtc,
        DateTime toUtc,
        PageRequest page,
        CancellationToken ct = default
    )
    {
        const string where = "cancelled = FALSE AND ends_utc > @fromUtc AND starts_utc < @toUtc";
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM events WHERE {where}", new { fromUtc, toUtc }, ct);
        page = page.ClampTo(total);
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM events WHERE {where} ORDER BY starts_utc, id LIMIT @Size OFFSET @Offset",
            new
            {
                fromUtc,
                toUtc,
                page.Size,
                page.Offset,
            },
            ct: ct
        );
        return Paged<EventInstance>.Of(rows.Select(r => r.ToEvent()).ToList(), total, page);
    }

    /// <summary>One page of the events that have ended (cancelled ones left out), newest first, with the total.</summary>
    public async Task<Paged<EventInstance>> PastPageAsync(DateTime nowUtc, PageRequest page, CancellationToken ct = default)
    {
        const string where = "cancelled = FALSE AND ends_utc <= @nowUtc";
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM events WHERE {where}", new { nowUtc }, ct);
        page = page.ClampTo(total);
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM events WHERE {where} ORDER BY starts_utc DESC, id DESC LIMIT @Size OFFSET @Offset",
            new
            {
                nowUtc,
                page.Size,
                page.Offset,
            },
            ct: ct
        );
        return Paged<EventInstance>.Of(rows.Select(r => r.ToEvent()).ToList(), total, page);
    }

    /// <summary>How many events still take sign-ups: not cancelled or closed, before the deadline, of an enabled type.</summary>
    public async Task<long> CountOpenAsync(DateTime nowUtc, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM events e JOIN event_types t ON t.id = e.type_id "
                + "WHERE e.cancelled = FALSE AND e.closed = FALSE AND e.deadline_utc > @nowUtc AND t.enabled = TRUE",
            new { nowUtc },
            ct
        );

    /// <summary>The type's next event that has not ended and is not cancelled: what the stable "next" link opens.</summary>
    public async Task<EventInstance?> NextForTypeAsync(long typeId, DateTime now, CancellationToken ct = default) =>
        (
            await db.QuerySingleOrDefaultAsync<Row>(
                $"SELECT {Columns} FROM events WHERE type_id = @typeId AND cancelled = FALSE AND ends_utc > @now ORDER BY starts_utc LIMIT 1",
                new { typeId, now },
                ct: ct
            )
        )?.ToEvent();

    /// <summary>Newest first, for the owner's list.</summary>
    public async Task<IReadOnlyList<EventInstance>> RecentAsync(DateTime sinceUtc, int limit, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE ends_utc > @sinceUtc ORDER BY starts_utc DESC, id DESC LIMIT @limit",
                new { sinceUtc, limit },
                ct: ct
            )
        )
            .Select(r => r.ToEvent())
            .ToList();

    /// <summary>The types (by id) that already have an event at each of the given starts.</summary>
    public async Task<IReadOnlySet<(long TypeId, DateTime StartsUtc)>> ExistingStartsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken ct = default
    ) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE starts_utc >= @fromUtc AND starts_utc < @toUtc",
                new { fromUtc, toUtc },
                ct: ct
            )
        )
            .Select(r => (r.TypeId, Utc(r.StartsUtc)))
            .ToHashSet();

    public async Task<bool> SetCancelledAsync(long id, bool cancelled, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE events SET cancelled = @cancelled WHERE id = @id", new { id, cancelled }, ct) > 0;

    public async Task<bool> SetClosedAsync(long id, bool closed, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE events SET closed = @closed WHERE id = @id", new { id, closed }, ct) > 0;

    public async Task<bool> SetNoteAsync(long id, string? note, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE events SET note = @note WHERE id = @id",
            new { id, note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() },
            ct
        ) > 0;

    /// <summary>
    /// Not-cancelled events that have not been announced yet and start within their own lead: <c>COALESCE(reminder_minutes, defaultLeadMinutes)</c>
    /// minutes (an event a mapping made carries the mapping's lead; the others use the site setting).
    /// </summary>
    public async Task<IReadOnlyList<EventInstance>> DueForReminderAsync(DateTime now, int defaultLeadMinutes, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM events WHERE cancelled = FALSE AND reminded_utc IS NULL AND starts_utc > @now "
                    + "AND starts_utc <= DATE_ADD(@now, INTERVAL COALESCE(reminder_minutes, @defaultLeadMinutes) MINUTE)",
                new { now, defaultLeadMinutes },
                ct: ct
            )
        )
            .Select(r => r.ToEvent())
            .ToList();

    /// <summary>Claims the reminder of one event; true for the one caller that set it (so it is raised once).</summary>
    public async Task<bool> MarkRemindedAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE events SET reminded_utc = @now WHERE id = @id AND reminded_utc IS NULL", new { id, now = Now }, ct)
        > 0;
}
