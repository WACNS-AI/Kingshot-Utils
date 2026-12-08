using Dapper;
using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Features.Verification;

/// <summary>All SQL of <c>verification_attempts</c> and <c>verification_images</c>.</summary>
public sealed class VerificationAttemptStore(IMySqlDb db)
{
    private const string Select = """
        SELECT a.id AS Id, a.user_id AS UserId, a.governor_id AS GovernorId, a.method AS Method, a.code AS Code, a.status AS Status,
               a.claim_id AS ClaimId, a.checks AS Checks, a.last_check_utc AS LastCheckUtc, a.last_result AS LastResult,
               CAST(a.flags_json AS CHAR) AS FlagsJson, a.created_utc AS CreatedUtc, a.expires_utc AS ExpiresUtc,
               a.decided_utc AS DecidedUtc, a.decided_by AS DecidedBy, u.display_name AS UserName
        FROM verification_attempts a
        JOIN users u ON u.id = a.user_id
        """;

    public async Task<VerificationAttempt?> GetAsync(long id, CancellationToken ct = default) =>
        Map((await db.QueryAsync<Row>($"{Select} WHERE a.id = @id", new { id }, ct: ct)).FirstOrDefault());

    /// <summary>The account's open attempt of a method, or null. At most one is open per account and method.</summary>
    public async Task<VerificationAttempt?> OpenAsync(long userId, string method, CancellationToken ct = default) =>
        Map(
            (
                await db.QueryAsync<Row>(
                    $"{Select} WHERE a.user_id = @userId AND a.method = @method AND a.status = 'open' ORDER BY a.id DESC LIMIT 1",
                    new { userId, method },
                    ct: ct
                )
            ).FirstOrDefault()
        );

    /// <summary>The account's open attempts of every method (any past <c>expires_utc</c> too: the caller decides what that means).</summary>
    public async Task<IReadOnlyList<VerificationAttempt>> OpenForUserAsync(long userId, CancellationToken ct = default) =>
        (await db.QueryAsync<Row>($"{Select} WHERE a.user_id = @userId AND a.status = 'open' ORDER BY a.id DESC", new { userId }, ct: ct)).Select(Map).Select(a => a!).ToList();

    public async Task<IReadOnlyList<VerificationAttempt>> ReviewAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<Row>($"{Select} WHERE a.status = 'review' ORDER BY a.created_utc, a.id", ct: ct)).Select(Map).Select(a => a!).ToList();

    /// <summary>Attempts the owner already decided or that ended some other way, newest first (for the admin page).</summary>
    public async Task<IReadOnlyList<VerificationAttempt>> RecentAsync(int take, CancellationToken ct = default) =>
        (await db.QueryAsync<Row>($"{Select} WHERE a.status NOT IN ('open', 'review') ORDER BY a.id DESC LIMIT @take", new { take }, ct: ct)).Select(Map).Select(a => a!).ToList();

    /// <summary>Attempts the account created since <paramref name="sinceUtc"/> (the daily cap; <c>ix_va_user</c> covers it).</summary>
    public Task<int> CreatedSinceAsync(long userId, string method, DateTime sinceUtc, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM verification_attempts WHERE user_id = @userId AND method = @method AND created_utc >= @sinceUtc",
            new { userId, method, sinceUtc },
            ct
        );

    /// <summary>The oldest attempt created since <paramref name="sinceUtc"/>; with the cap reached this says when the next code may be asked for.</summary>
    public Task<DateTime?> OldestCreatedSinceAsync(long userId, string method, DateTime sinceUtc, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<DateTime?>(
            "SELECT MIN(created_utc) FROM verification_attempts WHERE user_id = @userId AND method = @method AND created_utc >= @sinceUtc",
            new { userId, method, sinceUtc },
            ct
        );

    /// <summary>Inserts an open attempt as is (tests and seeding; a code asked for by a visitor goes through <see cref="StartAsync"/>).</summary>
    public Task<long> InsertAsync(long userId, string governorId, string method, string code, long? claimId, DateTime nowUtc, DateTime expiresUtc, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<long>(
            """
            INSERT INTO verification_attempts (user_id, governor_id, method, code, status, claim_id, created_utc, expires_utc)
            VALUES (@userId, @governorId, @method, @code, 'open', @claimId, @nowUtc, @expiresUtc);
            SELECT LAST_INSERT_ID();
            """,
            new
            {
                userId,
                governorId,
                method,
                code,
                claimId,
                nowUtc,
                expiresUtc,
            },
            ct
        );

    /// <summary>What <see cref="StartAsync"/> did: returned the open attempt, refused at the daily cap (with the oldest attempt in the day), or made one.</summary>
    public sealed record StartOutcome(VerificationAttempt? Existing, DateTime? CapOldestUtc, long? NewId);

    /// <summary>
    /// The open-attempt lookup, the daily cap and the insert in one transaction, under the same lock on the account's row as
    /// <see cref="ReserveCheckAsync"/>, so concurrent start requests cannot each pass the cap and get a code of their own.
    /// An open attempt for the same player and claim that has not run out is returned unchanged; any other open one ends here
    /// (expired or cancelled). <paramref name="dailyCap"/> null skips the cap (a claim's code, whose cap was checked with the claim).
    /// </summary>
    public async Task<StartOutcome> StartAsync(
        long userId,
        string governorId,
        string method,
        long? claimId,
        int? dailyCap,
        string code,
        DateTime nowUtc,
        DateTime expiresUtc,
        CancellationToken ct = default
    )
    {
        StartOutcome outcome = new(null, null, null);
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await conn.ExecuteScalarAsync<long>(new CommandDefinition("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, tx, cancellationToken: ct));
                var open = Map(
                    (
                        await conn.QueryAsync<Row>(
                            new CommandDefinition(
                                $"{Select} WHERE a.user_id = @userId AND a.method = @method AND a.status = 'open' ORDER BY a.id DESC LIMIT 1",
                                new { userId, method },
                                tx,
                                cancellationToken: ct
                            )
                        )
                    ).FirstOrDefault()
                );
                if (open is not null)
                {
                    if (open.ExpiresUtc > nowUtc && open.GovernorId == governorId && open.ClaimId == claimId)
                    {
                        outcome = new(open, null, null);
                        return;
                    }

                    // Run out, or for another player: it ends here and a new code starts.
                    await SetStatusInTxAsync(conn, tx, open.Id, open.ExpiresUtc <= nowUtc ? AttemptStatuses.Expired : AttemptStatuses.Cancelled, "user", nowUtc, ct);
                }

                if (dailyCap is { } cap)
                {
                    var since = nowUtc.AddHours(-24);
                    var day = await conn.QuerySingleAsync<WindowRow>(
                        new CommandDefinition(
                            "SELECT CAST(COUNT(*) AS SIGNED) AS Sum, MIN(created_utc) AS Oldest FROM verification_attempts WHERE user_id = @userId AND method = @method AND created_utc >= @since",
                            new { userId, method, since },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (day.Sum >= cap)
                    {
                        outcome = new(null, day.Oldest is { } o ? DateTime.SpecifyKind(o, DateTimeKind.Utc) : nowUtc, null);
                        return;
                    }
                }

                var id = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        """
                        INSERT INTO verification_attempts (user_id, governor_id, method, code, status, claim_id, created_utc, expires_utc)
                        VALUES (@userId, @governorId, @method, @code, 'open', @claimId, @nowUtc, @expiresUtc);
                        SELECT LAST_INSERT_ID();
                        """,
                        new
                        {
                            userId,
                            governorId,
                            method,
                            code,
                            claimId,
                            nowUtc,
                            expiresUtc,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                outcome = new(null, null, id);
            },
            ct
        );
        return outcome;
    }

    public enum Reservation
    {
        Reserved,
        UsedUp,
        RateLimited,
        NotOpen,
    }

    /// <summary>
    /// Takes one check of an open attempt <em>before</em> the live read, under a lock on the account's row so concurrent presses cannot all pass
    /// the per-code and per-hour limits: the limits are tested and <c>checks</c> is incremented in one transaction. A read that then fails or is
    /// cancelled keeps its check counted. <paramref name="oldestInWindowUtc"/> is when the hourly window began to hold checks (for the wait shown).
    /// </summary>
    public async Task<(Reservation Result, int Checks, DateTime? OldestInWindowUtc)> ReserveCheckAsync(
        long userId,
        long attemptId,
        int maxChecks,
        int perHour,
        DateTime nowUtc,
        CancellationToken ct = default
    )
    {
        var result = Reservation.NotOpen;
        var checks = 0;
        DateTime? oldest = null;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                result = Reservation.NotOpen;
                checks = 0;
                oldest = null;
                await conn.ExecuteScalarAsync<long>(new CommandDefinition("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, tx, cancellationToken: ct));
                var current = await conn.QuerySingleOrDefaultAsync<int?>(
                    new CommandDefinition(
                        "SELECT checks FROM verification_attempts WHERE id = @attemptId AND user_id = @userId AND status = 'open'",
                        new { attemptId, userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (current is not { } c)
                    return;
                checks = c;
                if (c >= maxChecks)
                {
                    result = Reservation.UsedUp;
                    return;
                }

                // Each check is its own row, so the window counts only the checks taken inside it (not an attempt's lifetime total).
                var since = nowUtc.AddHours(-1);
                var window = await conn.QuerySingleAsync<WindowRow>(
                    new CommandDefinition(
                        "SELECT CAST(COUNT(*) AS SIGNED) AS Sum, MIN(checked_utc) AS Oldest FROM verification_checks WHERE user_id = @userId AND checked_utc >= @since",
                        new { userId, since },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (window.Sum >= perHour)
                {
                    result = Reservation.RateLimited;
                    oldest = window.Oldest is { } o ? DateTime.SpecifyKind(o, DateTimeKind.Utc) : null;
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        UPDATE verification_attempts SET checks = checks + 1, last_check_utc = @nowUtc WHERE id = @attemptId;
                        INSERT INTO verification_checks (user_id, attempt_id, checked_utc) VALUES (@userId, @attemptId, @nowUtc);
                        """,
                        new { attemptId, userId, nowUtc },
                        tx,
                        cancellationToken: ct
                    )
                );
                checks = c + 1;
                result = Reservation.Reserved;
            },
            ct
        );
        return (result, checks, oldest);
    }

    /// <summary>Records what a reserved check found. False when the attempt is no longer open (another request ended it).</summary>
    public async Task<bool> SetResultAsync(long id, string? result, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE verification_attempts SET last_result = @result WHERE id = @id AND status = 'open'", new { id, result }, ct) > 0;

    /// <summary>Moves an open or waiting attempt to <paramref name="status"/>. False when it was already in a final state.</summary>
    public async Task<bool> SetStatusAsync(long id, string status, string? result, string? by, DateTime nowUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            """
            UPDATE verification_attempts SET status = @status, last_result = COALESCE(@result, last_result), decided_utc = @nowUtc, decided_by = @by
            WHERE id = @id AND status IN ('open', 'review')
            """,
            new
            {
                id,
                status,
                result,
                by,
                nowUtc,
            },
            ct
        ) > 0;

    /// <summary>The same inside the caller's transaction.</summary>
    public static async Task<bool> SetStatusInTxAsync(MySqlConnection conn, MySqlTransaction tx, long id, string status, string? by, DateTime nowUtc, CancellationToken ct) =>
        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE verification_attempts SET status = @status, decided_utc = @nowUtc, decided_by = @by WHERE id = @id AND status IN ('open', 'review')",
                new
                {
                    id,
                    status,
                    by,
                    nowUtc,
                },
                tx,
                cancellationToken: ct
            )
        ) > 0;

    // ---- sweep ---------------------------------------------------------------------------------------------------------

    public Task<int> DeleteExpiredImagesAsync(DateTime nowUtc, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM verification_images WHERE delete_after_utc <= @nowUtc", new { nowUtc }, ct);

    /// <summary>The ids of an attempt's saved pictures, in order (the admin page shows each through the owner-only image route).</summary>
    public async Task<IReadOnlyList<long>> ImageIdsAsync(long attemptId, CancellationToken ct = default) =>
        await db.QueryAsync<long>("SELECT id FROM verification_images WHERE attempt_id = @attemptId ORDER BY ord, id", new { attemptId }, ct: ct);

    public async Task<(byte[] Bytes, string Type)?> ImageAsync(long attemptId, long imageId, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<ImageRow>(
            "SELECT bytes AS Bytes, content_type AS Type FROM verification_images WHERE id = @imageId AND attempt_id = @attemptId AND delete_after_utc > UTC_TIMESTAMP(6)",
            new { attemptId, imageId },
            ct: ct
        )
            is { Bytes: { } bytes } row
            ? (bytes, row.Type)
            : null;

    public Task<int> DeleteImagesOfAsync(long attemptId, CancellationToken ct = default) =>
        db.ExecuteAsync("DELETE FROM verification_images WHERE attempt_id = @attemptId", new { attemptId }, ct);

    /// <summary>Open attempts past their end become <c>expired</c> (also those whose claim is gone). Returns how many.</summary>
    public Task<int> ExpireOpenAsync(DateTime nowUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE verification_attempts SET status = 'expired', decided_utc = @nowUtc, decided_by = 'sweep' WHERE status = 'open' AND expires_utc <= @nowUtc",
            new { nowUtc },
            ct
        );

    /// <summary>
    /// Open attempts whose pair no longer holds become <c>cancelled</c>: an own-ID attempt whose link changed, a claim attempt whose
    /// claim is no longer open (withdrawn, decided).
    /// </summary>
    public async Task<int> CancelOrphanedAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var own = await db.ExecuteAsync(
            """
            UPDATE verification_attempts a SET a.status = 'cancelled', a.decided_utc = @nowUtc, a.decided_by = 'sweep'
            WHERE a.status = 'open' AND a.claim_id IS NULL
              AND NOT EXISTS (SELECT 1 FROM governor_links l WHERE l.user_id = a.user_id AND l.governor_id = a.governor_id)
            """,
            new { nowUtc },
            ct
        );
        var claimed = await db.ExecuteAsync(
            """
            UPDATE verification_attempts a SET a.status = 'cancelled', a.decided_utc = @nowUtc, a.decided_by = 'sweep'
            WHERE a.status = 'open' AND a.claim_id IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM governor_claims c WHERE c.id = a.claim_id AND c.status = 'open')
            """,
            new { nowUtc },
            ct
        );
        return own + claimed;
    }

    /// <summary>Deletes attempts last changed before <paramref name="beforeUtc"/> that are over (never an open or waiting one).</summary>
    public Task<int> DeleteOldAsync(DateTime beforeUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "DELETE FROM verification_attempts WHERE status NOT IN ('open', 'review') AND COALESCE(decided_utc, last_check_utc, created_utc) < @beforeUtc",
            new { beforeUtc },
            ct
        );

    public Task<int> ReviewCountAsync(CancellationToken ct = default) =>
        db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM verification_attempts WHERE status = 'review'", ct: ct);

    private static VerificationAttempt? Map(Row? r) =>
        r is null
            ? null
            : new VerificationAttempt(
                r.Id,
                r.UserId,
                r.GovernorId,
                r.Method,
                r.Code,
                r.Status,
                r.ClaimId,
                r.Checks,
                Utc(r.LastCheckUtc),
                r.LastResult,
                r.FlagsJson,
                Utc(r.CreatedUtc)!.Value,
                Utc(r.ExpiresUtc)!.Value,
                Utc(r.DecidedUtc),
                r.DecidedBy,
                r.UserName
            );

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private sealed class WindowRow
    {
        public int Sum { get; set; }
        public DateTime? Oldest { get; set; }
    }

    private sealed class ImageRow
    {
        public byte[]? Bytes { get; set; }
        public string Type { get; set; } = "";
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string GovernorId { get; set; } = "";
        public string Method { get; set; } = "";
        public string Code { get; set; } = "";
        public string Status { get; set; } = "";
        public long? ClaimId { get; set; }
        public int Checks { get; set; }
        public DateTime? LastCheckUtc { get; set; }
        public string? LastResult { get; set; }
        public string? FlagsJson { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public DateTime? DecidedUtc { get; set; }
        public string? DecidedBy { get; set; }
        public string? UserName { get; set; }
    }
}
