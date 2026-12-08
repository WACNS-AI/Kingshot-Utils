using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>A signed-up player of an event who has a linked account, with the place they hold in the lineup (if any).</summary>
public sealed class SignedUpUser
{
    public long UserId { get; set; }
    public string GovernorId { get; set; } = "";
    public int? Team { get; set; }
    public int? RowNo { get; set; }
    public bool Captain { get; set; }
}

/// <summary>A hunt entrant (expected or joined) who has a linked account.</summary>
public sealed class HuntUser
{
    public long UserId { get; set; }
    public string GovernorId { get; set; } = "";
    public int? Rank { get; set; }
}

/// <summary>The few reads the source-driven audiences need. Each is one query bounded by the source (an event's sign-ups, a hunt's entries).</summary>
public sealed class NotifyAudienceStore(IMySqlDb db)
{
    /// <summary>Accounts whose "schedule" choice goes beyond their own sign-ups (<c>kingdom</c> or <c>all</c>). Events have no kingdom, so both count.</summary>
    public Task<IReadOnlyList<long>> WiderScheduleUsersAsync(CancellationToken ct) =>
        db.QueryAsync<long>(
            """
            SELECT s.user_id FROM notification_user_settings s JOIN users u ON u.id = s.user_id
            WHERE s.schedule_scope IN ('kingdom','all') AND u.banned_utc IS NULL ORDER BY s.user_id
            """,
            null,
            readOnly: true,
            ct: ct
        );

    /// <summary>Everyone signed up for the event whose governor is linked to an account, with their lineup slot (the slot columns are null on the bench or with no slot).</summary>
    public Task<IReadOnlyList<SignedUpUser>> SignedUpAsync(long eventId, CancellationToken ct) =>
        db.QueryAsync<SignedUpUser>(
            """
            SELECT gl.user_id AS UserId, s.governor_id AS GovernorId, l.team AS Team, l.row_no AS RowNo, COALESCE(l.captain, FALSE) AS Captain
            FROM event_signups s
            JOIN governor_links gl ON gl.governor_id = s.governor_id
            JOIN users u ON u.id = gl.user_id AND u.banned_utc IS NULL
            LEFT JOIN event_lineup_slots l ON l.event_id = s.event_id AND l.governor_id = s.governor_id
            WHERE s.event_id = @eventId
            ORDER BY gl.user_id
            """,
            new { eventId },
            readOnly: true,
            ct: ct
        );

    /// <summary>The hunt's entries that were expected or joined and whose governor is linked to an account.</summary>
    public Task<IReadOnlyList<HuntUser>> HuntEntrantsAsync(long huntId, CancellationToken ct) =>
        db.QueryAsync<HuntUser>(
            """
            SELECT gl.user_id AS UserId, e.governor_id AS GovernorId, e.rank_no AS `Rank`
            FROM bear_hunt_entries e
            JOIN governor_links gl ON gl.governor_id = e.governor_id
            JOIN users u ON u.id = gl.user_id AND u.banned_utc IS NULL
            WHERE e.hunt_id = @huntId AND (e.expected = TRUE OR e.joined = TRUE)
            ORDER BY gl.user_id
            """,
            new { huntId },
            readOnly: true,
            ct: ct
        );
}

/// <summary>Where a message's source id sits in <c>ScopeRef</c> and how it is read back.</summary>
public static class NotifyRefs
{
    public const string EventPrefix = "event:";

    public static string Event(long eventId) => EventPrefix + eventId.ToString(CultureInfo.InvariantCulture);

    public static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    public static long? EventId(string? scopeRef) =>
        scopeRef is not null && scopeRef.StartsWith(EventPrefix, StringComparison.Ordinal) && long.TryParse(scopeRef.AsSpan(EventPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public static long? PlainId(string? scopeRef) => long.TryParse(scopeRef, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}

/// <summary>"A new event": the accounts that chose to see more than their own sign-ups. Nobody has signed up for an event that was only just made.</summary>
public sealed class EventNewAudience(NotifyAudienceStore store) : INotificationAudience
{
    public string TypeKey => NotifyTypes.EventNew;

    public async Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct) =>
        (await store.WiderScheduleUsersAsync(ct).ConfigureAwait(false)).Select(id => new AudienceMember(id)).ToList();
}

/// <summary>
/// "Starting soon" for an owner event: the players signed up for it, plus the accounts that chose to see more than their own sign-ups. One
/// delivery per account: a player who is both gets the sign-up one (it names the player, so an opt-out applies).
/// </summary>
public sealed class ScheduleStartingAudience(NotifyAudienceStore store) : INotificationAudience
{
    public string TypeKey => NotifyTypes.ScheduleStarting;

    public async Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct)
    {
        if (NotifyRefs.EventId(message.ScopeRef) is not { } eventId)
            return [];
        var members = new Dictionary<long, AudienceMember>();
        foreach (var s in await store.SignedUpAsync(eventId, ct).ConfigureAwait(false))
            members.TryAdd(s.UserId, new AudienceMember(s.UserId, s.GovernorId));
        foreach (var id in await store.WiderScheduleUsersAsync(ct).ConfigureAwait(false))
            members.TryAdd(id, new AudienceMember(id));
        return members.Values.ToList();
    }
}

/// <summary>
/// "Lineup posted": every signed-up player with a linked account, told their own place or that they are not in it. The text carries no
/// other player's name.
/// </summary>
public sealed class LineupAudience(NotifyAudienceStore store, EventStore events, EventTypeStore types) : INotificationAudience
{
    public const string Placed = "placed";
    public const string Captain = "captain";
    public const string Bench = "bench";

    public string TypeKey => NotifyTypes.LineupPublished;

    public async Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct)
    {
        if (NotifyRefs.PlainId(message.ScopeRef) is not { } eventId || await events.GetAsync(eventId, ct).ConfigureAwait(false) is not { } ev)
            return [];
        var type = await types.GetAsync(ev.TypeId, ct).ConfigureAwait(false);
        var members = new Dictionary<long, AudienceMember>();
        foreach (var s in await store.SignedUpAsync(eventId, ct).ConfigureAwait(false))
            members.TryAdd(s.UserId, new AudienceMember(s.UserId, s.GovernorId, SlotArgs(s, type)));
        return members.Values.ToList();
    }

    /// <summary>The variant and place of one player. A slot outside the type's teams and rows (the bench is team 0) is not a place.</summary>
    public static Dictionary<string, object?> SlotArgs(SignedUpUser s, EventType? type)
    {
        var placed =
            type is { HasTeams: true }
            && s.Team is { } team
            && team >= 1
            && team <= type.Teams
            && (s.Captain || (s.RowNo is { } row && row >= 1 && row <= type.RowsPerTeam));
        if (!placed)
            return new Dictionary<string, object?> { [NotifyArgs.Variant] = Bench };
        return s.Captain
            ? new Dictionary<string, object?> { [NotifyArgs.Variant] = Captain, ["team"] = s.Team }
            : new Dictionary<string, object?> { [NotifyArgs.Variant] = Placed, ["team"] = s.Team, ["row"] = s.RowNo };
    }
}

/// <summary>"Bear Hunt results": the players with a line in the hunt, told their rank when the line has one.</summary>
public sealed class BearResultsAudience(NotifyAudienceStore store) : INotificationAudience
{
    public const string WithRank = "rank";

    public string TypeKey => NotifyTypes.BearResults;

    public async Task<IReadOnlyList<AudienceMember>> ResolveAsync(MessageRow message, CancellationToken ct)
    {
        if (NotifyRefs.PlainId(message.ScopeRef) is not { } huntId)
            return [];
        var members = new Dictionary<long, AudienceMember>();
        foreach (var e in await store.HuntEntrantsAsync(huntId, ct).ConfigureAwait(false))
        {
            var args = e.Rank is { } rank ? new Dictionary<string, object?> { [NotifyArgs.Variant] = WithRank, ["rank"] = rank } : null;
            // Two lines for one account (a second governor): the one with a rank is the better news.
            if (!members.TryGetValue(e.UserId, out var have) || (have.Args is null && args is not null))
                members[e.UserId] = new AudienceMember(e.UserId, e.GovernorId, args);
        }

        return members.Values.ToList();
    }
}
