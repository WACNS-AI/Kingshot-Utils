using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.History;

public static class WatchKind
{
    public const string Player = "player";
    public const string Alliance = "alliance";
}

/// <summary>One watched player (governor ID, uid when known) or alliance (kingdom and tag, aid when known).</summary>
public sealed record WatchEntry(int Id, string Kind, int? Kid, long? GovernorId, string? Tag, long? Uid, long? Aid, DateTime AddedUtc);

/// <summary>
/// The site-wide watchlist: players and alliances the owner follows. The snapshot job keeps their history current. Adding
/// an entry that exists only fills in a uid or aid it lacked. Players on the removal list are never added.
/// </summary>
[ListsPlayers(PrivacySurface.Target)]
public sealed class WatchlistStore(IMySqlDb db, TimeProvider time, Kingshot_Utils.Features.Privacy.IPlayerPrivacy? privacy = null)
{
    private sealed class Row
    {
        public int Id { get; set; }
        public string Kind { get; set; } = "";
        public int? Kid { get; set; }
        public long? GovernorId { get; set; }
        public string? Tag { get; set; }
        public long? Uid { get; set; }
        public long? Aid { get; set; }
        public DateTime AddedUtc { get; set; }
    }

    /// <summary>Alliances first, then players, each in the order they were added.</summary>
    public async Task<IReadOnlyList<WatchEntry>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, kind AS Kind, kid AS Kid, governor_id AS GovernorId, tag AS Tag, uid AS Uid, aid AS Aid, added_utc AS AddedUtc "
                + "FROM watchlist ORDER BY kind = 'player', added_utc, id",
            ct: ct
        );
        return rows.Select(ToEntry).ToList();
    }

    /// <summary>The most recently added entries first, up to <paramref name="limit"/> (clamped to 1..100).</summary>
    public async Task<IReadOnlyList<WatchEntry>> RecentAsync(int limit, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, kind AS Kind, kid AS Kid, governor_id AS GovernorId, tag AS Tag, uid AS Uid, aid AS Aid, added_utc AS AddedUtc "
                + "FROM watchlist ORDER BY added_utc DESC, id DESC LIMIT @limit",
            new { limit = Math.Clamp(limit, 1, 100) },
            ct: ct
        );
        return rows.Select(r => new WatchEntry(
                r.Id,
                r.Kind,
                r.Kid,
                r.GovernorId,
                r.Tag,
                r.Uid,
                r.Aid,
                DateTime.SpecifyKind(r.AddedUtc, DateTimeKind.Utc)
            ))
            .ToList();
    }

    /// <summary>
    /// One page of one kind, in the order added. Counts first and pulls a page number past the end back to the last page.
    /// </summary>
    public async Task<Paged<WatchEntry>> ListPagedAsync(string kind, PageRequest page, CancellationToken ct = default)
    {
        var total = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM watchlist WHERE kind = @kind", new { kind }, ct);
        var request = page.ClampTo(total);
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, kind AS Kind, kid AS Kid, governor_id AS GovernorId, tag AS Tag, uid AS Uid, aid AS Aid, added_utc AS AddedUtc "
                + "FROM watchlist WHERE kind = @kind ORDER BY added_utc, id LIMIT @Size OFFSET @Offset",
            new
            {
                kind,
                Size = request.Size,
                Offset = request.Offset,
            },
            ct: ct
        );
        return Paged<WatchEntry>.Of(rows.Select(ToEntry).ToList(), total, request);
    }

    private static WatchEntry ToEntry(Row r) =>
        new(r.Id, r.Kind, r.Kid, r.GovernorId, r.Tag, r.Uid, r.Aid, DateTime.SpecifyKind(r.AddedUtc, DateTimeKind.Utc));

    /// <returns>False when the player is on the removal list (nothing is added).</returns>
    public async Task<bool> AddPlayerAsync(long governorId, long? uid, long? userId, CancellationToken ct = default)
    {
        if (privacy is not null && await privacy.IsOptedOutAsync(governorId, uid, ct))
            return false;
        await db.ExecuteAsync(
            "INSERT INTO watchlist (kind, governor_id, uid, added_by_user_id, added_utc) VALUES ('player', @governorId, @uid, @userId, @now) AS new "
                + "ON DUPLICATE KEY UPDATE uid = COALESCE(watchlist.uid, new.uid)",
            new
            {
                governorId,
                uid,
                userId,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        );
        return true;
    }

    public Task AddAllianceAsync(int kid, string tag, long? aid, long? userId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "INSERT INTO watchlist (kind, kid, tag, aid, added_by_user_id, added_utc) VALUES ('alliance', @kid, @tag, @aid, @userId, @now) AS new "
                + "ON DUPLICATE KEY UPDATE aid = COALESCE(watchlist.aid, new.aid)",
            new
            {
                kid,
                tag,
                aid,
                userId,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        );

    public async Task<bool> RemoveAsync(int id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM watchlist WHERE id = @id", new { id }, ct) > 0;
}
