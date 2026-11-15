using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Events;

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
    /// Puts a signed-up player at a team and row (team 0: bench). Making someone captain moves that team's captain to
    /// row 1. False when the place does not exist or the player has not signed up.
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

        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                if (captain)
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "UPDATE event_lineup_slots SET captain = FALSE, row_no = 1, reason = @reason "
                                + "WHERE event_id = @id AND team = @team AND captain = TRUE AND governor_id <> @governorId",
                            new
                            {
                                id = ev.Id,
                                team,
                                governorId,
                                reason = LineupBuilder.ReasonOwner,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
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
            },
            ct
        );
        return true;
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
