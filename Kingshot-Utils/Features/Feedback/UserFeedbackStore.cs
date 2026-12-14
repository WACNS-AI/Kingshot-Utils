using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Feedback;

/// <summary>One note a member sent. <see cref="UserId"/> is the account link the privacy page lists; the owner's page shows the note, its language, the page it came from and when.</summary>
public sealed record FeedbackNote(long Id, long UserId, string? UserName, DateTime CreatedUtc, string Lang, string? Page, string Message, DateTime? HandledUtc);

/// <summary>All SQL of the notes (<c>user_feedback</c>). Deleted with the account (cascade) and by the daily purge.</summary>
public sealed class UserFeedbackStore(IMySqlDb db)
{
    public async Task<long> AddAsync(long userId, DateTime nowUtc, string lang, string? page, string message, CancellationToken ct)
    {
        await db.ExecuteAsync(
            "INSERT INTO user_feedback (user_id, created_utc, lang, page, message) VALUES (@userId, @nowUtc, @lang, @page, @message)",
            new
            {
                userId,
                nowUtc,
                lang,
                page,
                message,
            },
            ct
        );
        return await db.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", null, ct);
    }

    /// <summary>
    /// Adds the note only while the account has fewer than <paramref name="limit"/> notes since <paramref name="sinceUtc"/>. The account's
    /// <c>users</c> row is locked first (FOR UPDATE), so parallel posts from one account (on any app node) count and insert one at a time and
    /// cannot all pass the count. A plain INSERT ... SELECT with a count subquery would take shared gap locks under REPEATABLE READ, so
    /// parallel posts deadlock each other (and can run out of retries), and under READ COMMITTED it reads without locks and races.
    /// Returns false (nothing stored) when the allowance is used up.
    /// </summary>
    public async Task<bool> TryAddWithinLimitAsync(long userId, DateTime nowUtc, DateTime sinceUtc, int limit, string lang, string? page, string message, CancellationToken ct)
    {
        var args = new
        {
            userId,
            nowUtc,
            sinceUtc,
            lang,
            page,
            message,
        };
        var saved = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                saved = false;
                await conn.ExecuteScalarAsync<long>(new CommandDefinition("SELECT id FROM users WHERE id = @userId FOR UPDATE", args, tx, cancellationToken: ct));
                var count = await conn.ExecuteScalarAsync<int>(
                    new CommandDefinition("SELECT COUNT(*) FROM user_feedback WHERE user_id = @userId AND created_utc >= @sinceUtc", args, tx, cancellationToken: ct)
                );
                if (count >= limit)
                {
                    return;
                }
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO user_feedback (user_id, created_utc, lang, page, message) VALUES (@userId, @nowUtc, @lang, @page, @message)",
                        args,
                        tx,
                        cancellationToken: ct
                    )
                );
                saved = true;
            },
            ct
        );
        return saved;
    }

    /// <summary>How many notes this account sent since <paramref name="sinceUtc"/> (the per-day allowance).</summary>
    public async Task<int> CountSinceAsync(long userId, DateTime sinceUtc, CancellationToken ct) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_feedback WHERE user_id = @userId AND created_utc >= @sinceUtc", new { userId, sinceUtc }, ct);

    public async Task<int> CountOpenAsync(CancellationToken ct) => await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_feedback WHERE handled_utc IS NULL", null, ct);

    public async Task<int> CountAllAsync(CancellationToken ct) => await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_feedback", null, ct);

    /// <summary>Newest first; open notes only when <paramref name="openOnly"/>.</summary>
    public async Task<IReadOnlyList<FeedbackNote>> ListAsync(bool openOnly, int limit, CancellationToken ct)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT f.id AS Id, f.user_id AS UserId, u.display_name AS UserName, f.created_utc AS CreatedUtc, f.lang AS Lang, f.page AS Page, f.message AS Message, f.handled_utc AS HandledUtc "
                + "FROM user_feedback f LEFT JOIN users u ON u.id = f.user_id "
                + (openOnly ? "WHERE f.handled_utc IS NULL " : "")
                + "ORDER BY f.created_utc DESC, f.id DESC LIMIT @limit",
            new { limit },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new FeedbackNote(r.Id, r.UserId, r.UserName, r.CreatedUtc, r.Lang, r.Page, r.Message, r.HandledUtc)).ToList();
    }

    public Task<int> SetHandledAsync(long id, DateTime? handledUtc, CancellationToken ct) =>
        db.ExecuteAsync("UPDATE user_feedback SET handled_utc = @handledUtc WHERE id = @id", new { id, handledUtc }, ct);

    public Task<int> DeleteAsync(long id, CancellationToken ct) => db.ExecuteAsync("DELETE FROM user_feedback WHERE id = @id", new { id }, ct);

    public Task<int> PurgeAsync(DateTime beforeUtc, CancellationToken ct) => db.ExecuteAsync("DELETE FROM user_feedback WHERE created_utc < @beforeUtc", new { beforeUtc }, ct);

    private sealed class Row
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string? UserName { get; set; }
        public DateTime CreatedUtc { get; set; }
        public string Lang { get; set; } = "";
        public string? Page { get; set; }
        public string Message { get; set; } = "";
        public DateTime? HandledUtc { get; set; }
    }
}
