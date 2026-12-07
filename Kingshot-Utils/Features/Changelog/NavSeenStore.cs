using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>Which menu items a signed-in member has looked at (<c>user_nav_seen</c>). Deleted with the account.</summary>
public sealed class NavSeenStore(IMySqlDb db)
{
    private sealed record Row(string Nav_Key, DateTime Seen_Utc);

    public async Task<IReadOnlyDictionary<string, DateTime>> GetAsync(long userId, CancellationToken ct = default) =>
        (await db.QueryAsync<Row>("SELECT nav_key, seen_utc FROM user_nav_seen WHERE user_id = @userId", new { userId }, ct: ct).ConfigureAwait(false)).ToDictionary(
            r => r.Nav_Key,
            r => DateTime.SpecifyKind(r.Seen_Utc, DateTimeKind.Utc),
            StringComparer.Ordinal
        );

    public Task UpsertAsync(long userId, string key, DateTime seenUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO user_nav_seen (user_id, nav_key, seen_utc) VALUES (@userId, @key, @seenUtc)
            ON DUPLICATE KEY UPDATE seen_utc = GREATEST(seen_utc, VALUES(seen_utc))
            """,
            new { userId, key, seenUtc },
            ct
        );

    /// <summary>Forgets everything this member has seen (the dots come back).</summary>
    public Task ClearAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM user_nav_seen WHERE user_id = @userId", new { userId }, ct);
}
