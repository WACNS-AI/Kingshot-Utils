using System.Globalization;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.SitePages;

/// <summary>A tracked player's request to be removed from the site, waiting for the owner.</summary>
public sealed record RemovalRequest(long Id, string GovernorId, string? Contact, string Reason, DateTime CreatedUtc);

/// <summary>What a requester sees at their private link: no name, no contact. <see cref="Cleared"/> maps a store to the rows the accept deleted.</summary>
public sealed record RemovalStatus(string Status, DateTime CreatedUtc, DateTime? DecidedUtc, string? Note, IReadOnlyDictionary<string, int> Cleared);

/// <summary>A decided request as the owner's list shows it.</summary>
public sealed record DecidedRequest(long Id, string GovernorId, string Status, DateTime DecidedUtc, string? Note, IReadOnlyDictionary<string, int> Cleared, string Source);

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
    private long _cacheVersion;

    /// <summary>Drops the cached list and bumps the version, so a read that began before this call cannot store its older answer afterwards.</summary>
    private void InvalidateCache()
    {
        Interlocked.Increment(ref _cacheVersion);
        _cache = null;
    }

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
    public Task<bool> AcceptAsync(long requestId, long? decidedBy, string source, CancellationToken ct = default) =>
        AcceptAsync(requestId, decidedBy, source, null, ct);

    /// <summary>
    /// The same with the owner's optional <paramref name="note"/> to the requester. What the accept deleted is counted statement by statement into
    /// <c>cleared_json</c> ({"search_players":1,...}, counts only) on every request it closes, so each requester's status page can say what was removed.
    /// </summary>
    public async Task<bool> AcceptAsync(long requestId, long? decidedBy, string source, string? note, CancellationToken ct = default)
    {
        source = source == RemovalSources.Self ? RemovalSources.Self : RemovalSources.Owner;
        note = CapNote(note);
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
                // The nickname is read before the copies below are deleted: it is the only way left to hide this player where a name is printed without an ID.
                var hiddenName =
                    await conn.ExecuteScalarAsync<string?>(
                        new CommandDefinition("SELECT nick_name FROM search_players WHERE governor_id = @gid", new { gid }, tx, cancellationToken: ct)
                    )
                    ?? await conn.ExecuteScalarAsync<string?>(
                        new CommandDefinition(
                            "SELECT nick_name FROM player_snapshots WHERE governor_id = @gid AND nick_name IS NOT NULL ORDER BY day DESC LIMIT 1",
                            new { gid },
                            tx,
                            cancellationToken: ct
                        )
                    );
                hiddenName = string.IsNullOrWhiteSpace(hiddenName) ? null : hiddenName.Trim();
                var now = Now;

                var cleared = new SortedDictionary<string, int>(StringComparer.Ordinal);
                Task<int> Exec(string sql, object p) => conn.ExecuteAsync(new CommandDefinition(sql, p, tx, cancellationToken: ct));
                async Task Count(string store, string sql, object p)
                {
                    var n = await Exec(sql, p);
                    if (n > 0)
                        cleared[store] = cleared.GetValueOrDefault(store) + n;
                }

                await Exec(
                    """
                    INSERT INTO player_removals (governor_id, uid, removed_utc, request_id, source, hidden_name) VALUES (@governorId, @uid, @now, @requestId, @source, @hiddenName) AS new
                    ON DUPLICATE KEY UPDATE uid = COALESCE(new.uid, player_removals.uid), hidden_name = COALESCE(new.hidden_name, player_removals.hidden_name), removed_utc = new.removed_utc, request_id = new.request_id,
                        source = IF(player_removals.source = 'owner', player_removals.source, new.source)
                    """,
                    new
                    {
                        governorId,
                        uid,
                        now,
                        requestId,
                        source,
                        hiddenName,
                    }
                );
                await Count(
                    "search_players",
                    "DELETE FROM search_players WHERE governor_id = @gid OR (@uid IS NOT NULL AND uid = @uid)",
                    new { gid, uid = uidValue }
                );
                var keys = new List<string> { "player:governor:" + governorId };
                if (uid is not null)
                    keys.Add("player:uid:" + uid);
                await Count("stored_resources", "DELETE FROM stored_resources WHERE resource_key IN @keys", new { keys });
                await Count(
                    "player_snapshots",
                    "DELETE FROM player_snapshots WHERE governor_id = @gid OR (@uid IS NOT NULL AND uid = @uid)",
                    new { gid, uid = uidValue }
                );
                await Count(
                    "bear_hunt_entries",
                    "DELETE FROM bear_hunt_entries WHERE TRIM(LEADING '0' FROM governor_id) = @governorId",
                    new { governorId }
                );
                await Count(
                    "gift_code_players",
                    "UPDATE gift_code_players SET nickname = NULL, alliance_tag = NULL WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId)",
                    new { governorId }
                );
                if (uidValue is not null)
                {
                    await Count("alliance_roster_days", "DELETE FROM alliance_roster_days WHERE uid = @uid", new { uid = uidValue });
                    await Count("watchlist", "DELETE FROM watchlist WHERE kind = 'player' AND (governor_id = @gid OR uid = @uid)", new { gid, uid = uidValue });
                }
                else
                    await Count("watchlist", "DELETE FROM watchlist WHERE kind = 'player' AND governor_id = @gid", new { gid });
                // Intel data goes in the same transaction: an event handler after the commit is logged and skipped when it fails, with no retry.
                await Exec(
                    "DELETE FROM user_targets WHERE kind = 'player' AND (governor_id = @governorId OR (@uid IS NOT NULL AND uid = @uid))",
                    new { governorId, uid = uidValue }
                );
                await Exec("DELETE FROM transfer_moves WHERE governor_id = @gid OR (@uid IS NOT NULL AND uid = @uid)", new { gid, uid = uidValue });
                if (uidValue is not null)
                {
                    await Exec(
                        "DELETE FROM change_events WHERE (entity_kind = 'player' AND entity_id = @uid) OR subject_uid = @uid",
                        new { uid = uidValue }
                    );
                    await Exec("DELETE FROM player_troops WHERE uid = @uid", new { uid = uidValue });
                }

                await Exec(
                    "UPDATE player_removal_requests SET status = 'accepted', decided_utc = @now, decided_by = @decidedBy, decision_note = @note, cleared_json = @clearedJson "
                        + "WHERE TRIM(LEADING '0' FROM governor_id) = TRIM(LEADING '0' FROM @governorId) AND status = 'pending'",
                    new
                    {
                        now,
                        decidedBy,
                        governorId,
                        note,
                        clearedJson = System.Text.Json.JsonSerializer.Serialize(cleared),
                    }
                );
                accepted = true;
                optedGovernorId = governorId;
                optedUid = uid;
            },
            ct
        );
        if (accepted)
        {
            InvalidateCache();
            history?.InvalidateCounts(); // the player's snapshot rows are gone
            await events.PublishAsync(new PlayerOptedOut(optedGovernorId!, optedUid, source, Now), ct);
        }

        return accepted;
    }

    /// <summary>Closes a pending request without changing anything else. False when it is missing or already decided.</summary>
    public Task<bool> RejectAsync(long requestId, long? decidedBy, CancellationToken ct = default) => RejectAsync(requestId, decidedBy, null, ct);

    /// <summary>The same with the owner's optional <paramref name="note"/> to the requester (shown on the private status page).</summary>
    public async Task<bool> RejectAsync(long requestId, long? decidedBy, string? note, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE player_removal_requests SET status = 'rejected', decided_utc = @now, decided_by = @decidedBy, decision_note = @note "
                + "WHERE id = @requestId AND status = 'pending'",
            new
            {
                now = Now,
                decidedBy,
                requestId,
                note = CapNote(note),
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
        InvalidateCache();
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
        var version = Interlocked.Read(ref _cacheVersion);
        var rows = await db.QueryAsync<RemovalRow>("SELECT governor_id AS GovernorId, uid AS Uid FROM player_removals", ct: ct);
        var snapshot = new Snapshot(
            rows.Select(r => CanonicalId(r.GovernorId)).ToHashSet(StringComparer.Ordinal),
            rows.Where(r => !string.IsNullOrEmpty(r.Uid)).Select(r => CanonicalId(r.Uid!)).ToHashSet(StringComparer.Ordinal),
            now + CacheLifetime
        );
        // An accept or undo that ran while the query was in flight made these rows stale: use them once, never cache them.
        if (Interlocked.Read(ref _cacheVersion) == version)
        {
            _cache = snapshot;
            if (Interlocked.Read(ref _cacheVersion) != version)
                _cache = null;
        }

        return snapshot;
    }

    /// <summary>
    /// The status behind a receipt token, or null for an unknown or malformed one (the same answer for both). Only the token's SHA-256 is looked up;
    /// the result has dates, the status, the owner's note and the deleted counts, never a name or a contact.
    /// </summary>
    public async Task<RemovalStatus?> StatusByTokenAsync(string? token, CancellationToken ct = default)
    {
        if (!ReceiptTokens.LooksLikeToken(token))
            return null;
        var rows = await db.QueryAsync<StatusRow>(
            "SELECT status AS Status, created_utc AS CreatedUtc, decided_utc AS DecidedUtc, decision_note AS Note, cleared_json AS ClearedJson "
                + "FROM player_removal_requests WHERE receipt_hash = @hash",
            new { hash = ReceiptTokens.Hash(token!) },
            ct: ct
        );
        if (rows.FirstOrDefault() is not { } row)
            return null;
        IReadOnlyDictionary<string, int> cleared = new Dictionary<string, int>();
        if (!string.IsNullOrEmpty(row.ClearedJson))
        {
            try
            {
                cleared = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(row.ClearedJson) ?? [];
            }
            catch (System.Text.Json.JsonException)
            {
                // A row written by hand; show the status without the counts.
            }
        }

        return new RemovalStatus(
            row.Status,
            DateTime.SpecifyKind(row.CreatedUtc, DateTimeKind.Utc),
            row.DecidedUtc is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null,
            row.Note,
            cleared
        );
    }

    /// <summary>The counts and note of a decided request by id (admin lists show them on each decided row).</summary>
    public async Task<IReadOnlyList<DecidedRequest>> DecidedAsync(int limit, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<DecidedRow>(
            "SELECT id AS Id, governor_id AS GovernorId, status AS Status, decided_utc AS DecidedUtc, decision_note AS Note, cleared_json AS ClearedJson, source AS Source "
                + "FROM player_removal_requests WHERE status <> 'pending' ORDER BY decided_utc DESC, id DESC LIMIT @limit",
            new { limit },
            ct: ct
        );
        return rows
            .Select(r =>
            {
                var cleared = new Dictionary<string, int>();
                if (!string.IsNullOrEmpty(r.ClearedJson))
                {
                    try
                    {
                        cleared = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(r.ClearedJson) ?? [];
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        // ignored: counts are a courtesy
                    }
                }

                return new DecidedRequest(r.Id, r.GovernorId, r.Status, DateTime.SpecifyKind(r.DecidedUtc ?? DateTime.UnixEpoch, DateTimeKind.Utc), r.Note, cleared, r.Source);
            })
            .ToList();
    }

    /// <summary>Clears contact and address on requests decided before <paramref name="beforeUtc"/>. Returns how many rows changed.</summary>
    public Task<int> ScrubContactsAsync(DateTime beforeUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE player_removal_requests SET contact = NULL, ip = NULL "
                + "WHERE status <> 'pending' AND decided_utc IS NOT NULL AND decided_utc <= @beforeUtc AND (contact IS NOT NULL OR ip IS NOT NULL)",
            new { beforeUtc },
            ct
        );

    /// <summary>Deletes requests decided before <paramref name="beforeUtc"/> (the removal list entry stays: it is what honours the opt-out).</summary>
    public Task<int> DeleteDecidedAsync(DateTime beforeUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "DELETE FROM player_removal_requests WHERE status <> 'pending' AND decided_utc IS NOT NULL AND decided_utc <= @beforeUtc",
            new { beforeUtc },
            ct
        );

    private sealed class StatusRow
    {
        public string Status { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public DateTime? DecidedUtc { get; set; }
        public string? Note { get; set; }
        public string? ClearedJson { get; set; }
    }

    private sealed class DecidedRow
    {
        public long Id { get; set; }
        public string GovernorId { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime? DecidedUtc { get; set; }
        public string? Note { get; set; }
        public string? ClearedJson { get; set; }
        public string Source { get; set; } = "";
    }

    public const int MaxNote = 300;

    private static string? CapNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : Cap(note.Trim(), MaxNote);

    internal static string CanonicalId(string id) =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : id;

    private static RemovalRequest ToRequest(RequestRow r) =>
        new(r.Id, r.GovernorId, r.Contact, r.Reason, DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc));

    private static string Cap(string value, int max) => value.Length <= max ? value : value[..max];
}
