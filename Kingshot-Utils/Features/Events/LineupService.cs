using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Events;

/// <summary>The owner published (or re-published) an event's lineup. A bot would post its link.</summary>
public sealed record LineupPublished(long EventId, string Code, long TypeId, DateTime OccurredUtc) : IDomainEvent;

/// <summary>
/// An event's lineup: suggested from the sign-ups by <see cref="LineupBuilder"/>, adjusted by the owner, then published
/// as a shareable page. Slots live in <c>event_lineup_slots</c>; removing a sign-up removes its slot.
/// </summary>
public sealed class LineupService(IMySqlDb db, SignupService signups, IDomainEventPublisher events, TimeProvider time)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public string GovernorId { get; set; } = "";
        public int Team { get; set; }
        public int RowNo { get; set; }
        public bool Captain { get; set; }
        public string? Reason { get; set; }
    }

    /// <summary>A bench slot joined to its sign-up: the slot columns here, the sign-up columns from <see cref="SignupService.Row"/>.</summary>
    private sealed class BenchRow : SignupService.Row
    {
        public int Team { get; set; }
        public int RowNo { get; set; }
        public bool Captain { get; set; }
        public string? Reason { get; set; }
    }

    /// <summary>The slots placed on a team: a captain, or a row within the type's rows. Bench slots are left out.</summary>
    public async Task<IReadOnlyList<LineupSlot>> PlacedAsync(long eventId, EventType type, CancellationToken ct = default) => (
            await db.QueryAsync<Row>(
                "SELECT governor_id AS GovernorId, team AS Team, row_no AS RowNo, captain AS Captain, reason AS Reason "
                    + "FROM event_lineup_slots WHERE event_id = @eventId AND team BETWEEN 1 AND @teams AND (captain = TRUE OR row_no BETWEEN 1 AND @rows)",
                new
                {
                    eventId,
                    teams = type.Teams,
                    rows = type.RowsPerTeam,
                },
                ct: ct
            )
        ).Select(r => new LineupSlot(r.GovernorId, r.Team, r.RowNo, r.Captain, r.Reason ?? LineupBuilder.ReasonOwner)).ToList();

    /// <summary>One page of the bench: signed-up players without a place, strongest first, with the total.</summary>
    public async Task<Paged<LineupMember>> BenchPageAsync(long eventId, EventType type, PageRequest page, CancellationToken ct = default)
    {
        const string onBench = "NOT (l.team BETWEEN 1 AND @teams AND (l.captain = TRUE OR l.row_no BETWEEN 1 AND @rows))";
        var args = new
        {
            eventId,
            teams = type.Teams,
            rows = type.RowsPerTeam,
        };
        var total = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM event_lineup_slots l JOIN event_signups s ON s.event_id = l.event_id AND s.governor_id = l.governor_id AND s.state = 'in' "
                + $"WHERE l.event_id = @eventId AND {onBench}",
            args,
            ct
        );
        page = page.ClampTo(total);
        // The sign-up columns come from a derived table, so the unqualified names in SignupService.Columns stay unambiguous.
        var rows = await db.QueryAsync<BenchRow>(
            $"SELECT l.team AS Team, l.row_no AS RowNo, l.captain AS Captain, l.reason AS Reason, s.* "
                + $"FROM event_lineup_slots l JOIN (SELECT {SignupService.Columns} FROM event_signups WHERE event_id = @eventId AND state = 'in') s "
                + "ON s.GovernorId = l.governor_id "
                + $"WHERE l.event_id = @eventId AND {onBench} "
                + "ORDER BY s.Power IS NULL, s.Power DESC, s.CreatedUtc, s.Id LIMIT @Size OFFSET @Offset",
            new
            {
                eventId,
                teams = type.Teams,
                rows = type.RowsPerTeam,
                page.Size,
                page.Offset,
            },
            ct: ct
        );
        return Paged<LineupMember>.Of(
            rows.Select(r => new LineupMember(
                    r.ToSignup(),
                    new LineupSlot(r.GovernorId, r.Team, r.RowNo, r.Captain, r.Reason ?? LineupBuilder.ReasonOwner)
                ))
                .ToList(),
            total,
            page
        );
    }

    public async Task<IReadOnlyList<LineupSlot>> GetAsync(long eventId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                "SELECT governor_id AS GovernorId, team AS Team, row_no AS RowNo, captain AS Captain, reason AS Reason "
                    + "FROM event_lineup_slots WHERE event_id = @eventId",
                new { eventId },
                ct: ct
            )
        )
            .Select(r => new LineupSlot(r.GovernorId, r.Team, r.RowNo, r.Captain, r.Reason ?? LineupBuilder.ReasonOwner))
            .ToList();

    /// <summary>Replaces the lineup with a fresh suggestion from the current sign-ups. False for an event without teams.</summary>
    public async Task<bool> SuggestAsync(EventInstance ev, EventType type, CancellationToken ct = default)
    {
        if (!type.HasTeams)
            return false;
        var list = await signups.ListAsync(ev.Id, ct);
        var slots = LineupBuilder.Suggest(
            list.Select(s => new LineupCandidate(s.GovernorId, s.Power)).ToList(),
            type.Teams,
            type.RowsPerTeam,
            type.RowSize
        );
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await conn.QuerySingleOrDefaultAsync<long?>(
                    new CommandDefinition("SELECT id FROM events WHERE id = @id FOR UPDATE", new { id = ev.Id }, tx, cancellationToken: ct)
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "DELETE FROM event_lineup_slots WHERE event_id = @id",
                        new { id = ev.Id },
                        tx,
                        cancellationToken: ct
                    )
                );
                foreach (var s in slots)
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT INTO event_lineup_slots (event_id, governor_id, team, row_no, captain, reason) "
                                + "VALUES (@id, @GovernorId, @Team, @Row, @Captain, @Reason)",
                            new
                            {
                                id = ev.Id,
                                s.GovernorId,
                                s.Team,
                                s.Row,
                                s.Captain,
                                s.Reason,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE events SET lineup_updated_utc = @now WHERE id = @id",
                        new { id = ev.Id, now = Now },
                        tx,
                        cancellationToken: ct
                    )
                );
            },
            ct
        );
        return true;
    }

    /// <summary>
    /// Puts a signed-up player at a team and row (team 0: bench). A displaced captain goes to the first row with room
    /// or to the bench. Returns false if the destination is unavailable or the player has not signed up.
    /// </summary>
    public async Task<bool> MoveAsync(
        EventInstance ev,
        EventType type,
        string governorId,
        int team,
        int row,
        bool captain,
        CancellationToken ct = default
    )
    {
        if (!type.HasTeams || team < 0 || team > type.Teams)
            return false;
        if (team == 0)
            (row, captain) = (0, false);
        else if (captain)
            row = 0;
        else if (row < 1 || row > type.RowsPerTeam)
            return false;
        if (!(await signups.ListAsync(ev.Id, ct)).Any(s => s.GovernorId == governorId))
            return false;

        var moved = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                // Use the event row to serialize lineup changes before counting its slots.
                var eventId = await conn.QuerySingleOrDefaultAsync<long?>(
                    new CommandDefinition("SELECT id FROM events WHERE id = @id FOR UPDATE", new { id = ev.Id }, tx, cancellationToken: ct)
                );
                if (eventId is null)
                    return;

                if (team > 0)
                {
                    var occupiedRows = await conn.QueryAsync<int>(
                        new CommandDefinition(
                            "SELECT row_no FROM event_lineup_slots WHERE event_id = @id AND team = @team AND captain = FALSE AND governor_id <> @governorId",
                            new { id = ev.Id, team, governorId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    var occupancy = occupiedRows.ToLookup(r => r);
                    if (!captain && occupancy[row].Count() >= type.RowSize)
                        return;

                    if (captain)
                    {
                        var demotedRow = Enumerable.Range(1, type.RowsPerTeam).FirstOrDefault(r => occupancy[r].Count() < type.RowSize);
                        await conn.ExecuteAsync(
                            new CommandDefinition(
                                "UPDATE event_lineup_slots SET captain = FALSE, team = @demotedTeam, row_no = @demotedRow, reason = @reason "
                                    + "WHERE event_id = @id AND team = @team AND captain = TRUE AND governor_id <> @governorId",
                                new
                                {
                                    id = ev.Id,
                                    team,
                                    governorId,
                                    demotedTeam = demotedRow == 0 ? 0 : team,
                                    demotedRow,
                                    reason = LineupBuilder.ReasonOwner,
                                },
                                tx,
                                cancellationToken: ct
                            )
                        );
                    }
                }
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO event_lineup_slots (event_id, governor_id, team, row_no, captain, reason)
                        VALUES (@id, @governorId, @team, @row, @captain, @reason) AS n
                        ON DUPLICATE KEY UPDATE team = n.team, row_no = n.row_no, captain = n.captain, reason = n.reason
                        """,
                        new
                        {
                            id = ev.Id,
                            governorId,
                            team,
                            row,
                            captain,
                            reason = LineupBuilder.ReasonOwner,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE events SET lineup_updated_utc = @now WHERE id = @id",
                        new { id = ev.Id, now = Now },
                        tx,
                        cancellationToken: ct
                    )
                );
                moved = true;
            },
            ct
        );
        return moved;
    }

    /// <summary>Publishes or hides the lineup page. Publishing raises <see cref="LineupPublished"/>.</summary>
    public async Task SetPublishedAsync(EventInstance ev, bool published, CancellationToken ct = default)
    {
        await db.ExecuteAsync(
            "UPDATE events SET lineup_published_utc = @at WHERE id = @id",
            new { id = ev.Id, at = published ? Now : (DateTime?)null },
            ct
        );
        if (published)
            await events.PublishAsync(new LineupPublished(ev.Id, ev.Code, ev.TypeId, Now), ct);
    }
}
