using System.Globalization;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.SitePages;

/// <summary>A tracked player's request to be removed from the site, waiting for the owner.</summary>
public sealed record RemovalRequest(long Id, string GovernorId, string? Contact, string Reason, DateTime CreatedUtc);

/// <summary>A player the site deletes and no longer saves. <see cref="Uid"/> is the uid known when the request was accepted.</summary>
public sealed record PlayerRemoval(string GovernorId, string? Uid, DateTime RemovedUtc, string Source = RemovalSources.Owner);

/// <summary>
/// The removal list. A tracked player files a request (<see cref="RequestAsync"/>); the owner accepts or rejects it in
/// admin. Accepting puts the governor ID (and the uid the search index knows for it) on the list and deletes the stored
/// player copies and search rows; from then on every writer of player data asks <see cref="IsRemovedAsync"/> first.
/// Undo only takes the player off the list, so the site may save them again: deleted copies are not restored.
/// </summary>
public sealed class PlayerRemovals(IMySqlDb db, TimeProvider time, IDomainEventPublisher events, Kingshot_Utils.Features.History.HistoryStore? history = null)
{
    public const int MaxReason = 500;
    public const int MaxContact = 200;

    /// <summary>How long one node trusts its copy of the list; another node's accept or undo shows within this.</summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    private sealed record Snapshot(HashSet<string> GovernorIds, HashSet<string> Uids, DateTimeOffset ExpiresUtc);

    private volatile Snapshot? _cache;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class RequestRow
    {
        public long Id { get; set; }
        public string GovernorId { get; set; } = "";
        public string? Contact { get; set; }
        public string Reason { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public string Status { get; set; } = "";
    }

    private sealed class RemovalRow
    {
        public string GovernorId { get; set; } = "";
        public string? Uid { get; set; }
        public DateTime RemovedUtc { get; set; }
        public string Source { get; set; } = RemovalSources.Owner;
    }

    /// <summary>
    /// Files a pending request from the public form and raises <see cref="RemovalRequested"/>. Callers validate the ID and
    /// lengths; this trims and caps defensively. Returns the receipt: its token is shown once, only the hash is stored.
    /// </summary>
    public Task<RemovalReceipt> RequestAsync(string governorId, string? contact, string reason, string? ip, CancellationToken ct = default) =>
        RequestAsync(governorId, contact, reason, ip, userId: null, RemovalSources.Form, ct);

    /// <summary>
    /// The same with the signed-in account that filed it and the request's <paramref name="source"/> (<see cref="RemovalSources.Form"/>
    /// or <see cref="RemovalSources.Self"/>). Only a form request raises <see cref="RemovalRequested"/>: a self request is
    /// accepted by the caller straight away, and the owner is not asked to review it.
    /// </summary>
    public async Task<RemovalReceipt> RequestAsync(
        string governorId,
        string? contact,
        string reason,
        string? ip,
        long? userId,
        string source,
        CancellationToken ct = default
    )
    {
        governorId = CanonicalId(governorId);
        contact = string.IsNullOrWhiteSpace(contact) ? null : Cap(contact.Trim(), MaxContact);
        source = source == RemovalSources.Self ? RemovalSources.Self : RemovalSources.Form;
        var (token, hash) = ReceiptTokens.Create();
        var now = Now;
        var id = await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO player_removal_requests (governor_id, contact, reason, ip, status, created_utc, receipt_hash, source, user_id)
            VALUES (@governorId, @contact, @reason, @ip, 'pending', @now, @hash, @source, @userId);
            SELECT LAST_INSERT_ID();
            """,
            new
            {
                governorId,
                contact,
                reason = Cap(reason.Trim(), MaxReason),
                ip = ip is null ? null : Cap(ip, 45),
                now,
                hash,
                source,
                userId,
            },
            ct
        );
        if (source == RemovalSources.Form)
            await events.PublishAsync(new RemovalRequested(id, governorId, now), ct);
        return new RemovalReceipt(id, token);
    }

    /// <summary>Tells the owner a request is waiting; used when a self request could not be accepted after all.</summary>
    internal Task PublishRequestedAsync(long requestId, string governorId, CancellationToken ct) =>
        events.PublishAsync(new RemovalRequested(requestId, CanonicalId(governorId), Now), ct);

    /// <summary>Requests waiting for the owner, oldest first.</summary>
    public async Task<IReadOnlyList<RemovalRequest>> PendingAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<RequestRow>(
            "SELECT id AS Id, governor_id AS GovernorId, contact AS Contact, reason AS Reason, created_utc AS CreatedUtc, status AS Status "
                + "FROM player_removal_requests WHERE status = 'pending' ORDER BY created_utc, id",
            ct: ct
        );
        return rows.Select(ToRequest).ToList();
    }

    /// <summary>The status of one request ("pending", "accepted", "rejected"), or null when it does not exist.</summary>
    public Task<string?> StatusAsync(long requestId, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<string>("SELECT status FROM player_removal_requests WHERE id = @requestId", new { requestId }, ct);

    /// <summary>
    /// Puts the request's governor ID on the list, closes every pending request for that ID, and deletes the stored
    /// player copies, search rows, history snapshots, watchlist entries and Bear Hunt entries for the ID and its known uid. False when the request is missing or already decided.
    /// </summary>
    public Task<bool> AcceptAsync(long requestId, long? decidedBy, CancellationToken ct = default) =>
        AcceptAsync(requestId, decidedBy, RemovalSources.Owner, ct);

    /// <summary>The same, recording who decided: <see cref="RemovalSources.Owner"/> or <see cref="RemovalSources.Self"/> (the verified holder, accepted at once). Raises <see cref="PlayerOptedOut"/> only.</summary>
    public async Task<bool> AcceptAsync(long requestId, long? decidedBy, string source, CancellationToken ct = default)
    {
        source = source == RemovalSources.Self ? RemovalSources.Self : RemovalSources.Owner;
        var accepted = false;
        string? optedGovernorId = null,
            optedUid = null;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                accepted = false;
                var governorId = await conn.ExecuteScalarAsync<string>(
                    new CommandDefinition(
                        "SELECT governor_id FROM player_removal_requests WHERE id = @requestId AND status = 'pending' FOR UPDATE",
                        new { requestId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (governorId is null)
                    return;

                governorId = CanonicalId(governorId);
                var gid = long.Parse(governorId, CultureInfo.InvariantCulture);
                var uidValue =
                    await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition("SELECT uid FROM search_players WHERE governor_id = @gid", new { gid }, tx, cancellationToken: ct)
                    )
                    ?? await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT uid FROM player_snapshots WHERE governor_id = @gid ORDER BY day DESC LIMIT 1",
                            new { gid },
                            tx,
                            cancellationToken: ct
                        )
                    );
                var uid = uidValue?.ToString(CultureInfo.InvariantCulture);
                var now = Now;

                Task<int> Exec(string sql, object p) => conn.ExecuteAsync(new CommandDefinition(sql, p, tx, cancellationToken: ct));

                await Exec(
                    """
                    INSERT INTO player_removals (governor_id, uid, removed_utc, request_id, source) VALUES (@governorId, @uid, @now, @requestId, @source) AS new
                    ON DUPLICATE KEY UPDATE uid = COALESCE(new.uid, player_removals.uid), removed_utc = new.removed_utc, request_id = new.request_id,
                        source = IF(player_removals.source = 'owner', player_removals.source, new.source)
                    """,
                    new
                    {
                        governorId,
                        uid,
                        now,
                        requestId,
                        source,
                    }
                );
                await Exec(
                    "UPDATE player_removal_requests SET status = 'accepted', decided_utc = @now, decided_by = @decidedBy "
                        + "WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId) AND status = 'pending'",
                    new
                    {
                        now,
                        decidedBy,
                        governorId,
                    }
                );
                await Exec(
                    "DELETE FROM search_players WHERE governor_id = @gid OR (@uid IS NOT NULL AND uid = @uid)",
                    new { gid, uid = uidValue }
                );
                var keys = new List<string> { "player:governor:" + governorId };
                if (uid is not null)
                    keys.Add("player:uid:" + uid);
                await Exec("DELETE FROM stored_resources WHERE resource_key IN @keys", new { keys });
                await Exec(
                    "DELETE FROM player_snapshots WHERE governor_id = @gid OR (@uid IS NOT NULL AND uid = @uid)",
                    new { gid, uid = uidValue }
                );
                await Exec(
                    "DELETE FROM bear_hunt_entries WHERE TRIM(LEADING '0' FROM governor_id) = @governorId",
                    new { governorId }
                );
                await Exec(
                    "UPDATE gift_code_players SET nickname = NULL, alliance_tag = NULL WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId)",
                    new { governorId }
                );
                if (uidValue is not null)
                {
                    await Exec("DELETE FROM alliance_roster_days WHERE uid = @uid", new { uid = uidValue });
                    await Exec("DELETE FROM watchlist WHERE kind = 'player' AND (governor_id = @gid OR uid = @uid)", new { gid, uid = uidValue });
                }
                else
                    await Exec("DELETE FROM watchlist WHERE kind = 'player' AND governor_id = @gid", new { gid });
                accepted = true;
                optedGovernorId = governorId;
                optedUid = uid;
            },
            ct
        );
        if (accepted)
        {
            _cache = null;
            history?.InvalidateCounts(); // the player's snapshot rows are gone
            await events.PublishAsync(new PlayerOptedOut(optedGovernorId!, optedUid, source, Now), ct);
        }

        return accepted;
    }

    /// <summary>Closes a pending request without changing anything else. False when it is missing or already decided.</summary>
    public async Task<bool> RejectAsync(long requestId, long? decidedBy, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE player_removal_requests SET status = 'rejected', decided_utc = @now, decided_by = @decidedBy "
                + "WHERE id = @requestId AND status = 'pending'",
            new
            {
                now = Now,
                decidedBy,
                requestId,
            },
            ct
        ) > 0;

    /// <summary>Everyone on the list, most recently removed first.</summary>
    public async Task<IReadOnlyList<PlayerRemoval>> RemovedAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<RemovalRow>(
            "SELECT governor_id AS GovernorId, uid AS Uid, removed_utc AS RemovedUtc, source AS Source FROM player_removals ORDER BY removed_utc DESC, governor_id",
            ct: ct
        );
        return rows.Select(r => new PlayerRemoval(r.GovernorId, r.Uid, DateTime.SpecifyKind(r.RemovedUtc, DateTimeKind.Utc), r.Source)).ToList();
    }

    /// <summary>Takes a player off the list, so the site may save them again. Copies deleted on accept stay deleted.</summary>
    public async Task<bool> UndoAsync(string governorId, CancellationToken ct = default)
    {
        var removed = await db.ExecuteAsync("DELETE FROM player_removals WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId)", new { governorId }, ct) > 0;
        _cache = null;
        if (removed)
            await events.PublishAsync(new PlayerOptOutReverted(CanonicalId(governorId), Now), ct);
        return removed;
    }

    /// <summary>Who put the player on the list ("owner" or "self"), or null when they are not on it.</summary>
    public Task<string?> SourceAsync(string governorId, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<string>(
            "SELECT source FROM player_removals WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId)",
            new { governorId },
            ct
        );

    /// <summary>
    /// True when the governor ID or the uid is on the list. Served from a copy of the list that each node keeps for at
    /// most <see cref="CacheLifetime"/>; accept and undo on this node clear it at once.
    /// </summary>
    public async Task<bool> IsRemovedAsync(string? governorId, string? uid, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(governorId) && string.IsNullOrEmpty(uid))
            return false;
        var set = await SnapshotAsync(ct);
        return (!string.IsNullOrEmpty(governorId) && set.GovernorIds.Contains(CanonicalId(governorId)))
            || (!string.IsNullOrEmpty(uid) && set.Uids.Contains(CanonicalId(uid)));
    }

    /// <summary>The same check for numeric IDs (search rows, MightPulse DTOs).</summary>
    public Task<bool> IsRemovedAsync(long? governorId, long? uid, CancellationToken ct = default) =>
        IsRemovedAsync(governorId?.ToString(CultureInfo.InvariantCulture), uid?.ToString(CultureInfo.InvariantCulture), ct);

    /// <summary>The governor IDs on the list (for views that mark removed players, such as an alliance roster).</summary>
    public async Task<IReadOnlySet<string>> RemovedGovernorIdsAsync(CancellationToken ct = default) =>
        (await SnapshotAsync(ct)).GovernorIds;

    private async Task<Snapshot> SnapshotAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (_cache is { } cached && cached.ExpiresUtc > now)
            return cached;
        var rows = await db.QueryAsync<RemovalRow>("SELECT governor_id AS GovernorId, uid AS Uid FROM player_removals", ct: ct);
        var snapshot = new Snapshot(
            rows.Select(r => CanonicalId(r.GovernorId)).ToHashSet(StringComparer.Ordinal),
            rows.Where(r => !string.IsNullOrEmpty(r.Uid)).Select(r => CanonicalId(r.Uid!)).ToHashSet(StringComparer.Ordinal),
            now + CacheLifetime
        );
        _cache = snapshot;
        return snapshot;
    }

    internal static string CanonicalId(string id) =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : id;

    private static RemovalRequest ToRequest(RequestRow r) =>
        new(r.Id, r.GovernorId, r.Contact, r.Reason, DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc));

    private static string Cap(string value, int max) => value.Length <= max ? value : value[..max];
}
