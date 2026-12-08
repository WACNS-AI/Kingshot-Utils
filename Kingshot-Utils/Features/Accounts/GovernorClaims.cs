using System.Security.Cryptography;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Accounts;

public enum GovernorClaimStatus
{
    Open,
    Approved,
    Rejected,
    Withdrawn,
}

/// <summary>
/// A claim on a governor ID another account holds. <see cref="HolderUserId"/> is the account that held the ID when the
/// claim was filed, and the account that lost it once approved. <see cref="HasScreenshot"/> is false once the screenshot
/// was deleted after the decision.
/// </summary>
public sealed record GovernorClaim(
    long Id,
    string GovernorId,
    long ClaimantUserId,
    string? ClaimantName,
    long? HolderUserId,
    string? HolderName,
    string Code,
    string? Note,
    bool HasScreenshot,
    GovernorClaimStatus Status,
    string? DecisionNote,
    DateTime CreatedUtc,
    DateTime? DecidedUtc,
    string Method = "screenshot",
    long? AttemptId = null,
    string? AutoResult = null
);

public enum ClaimDecisionResult
{
    Done,

    /// <summary>No open claim with that id (already decided, withdrawn, or never existed).</summary>
    NotOpen,
}

/// <summary>
/// The owner approved or rejected a claim (not a withdrawal: the claimant did that themselves). Raised after the decision is saved; it carries
/// ids only, the decision note is read when the notice is built.
/// </summary>
public sealed record ClaimDecided(long ClaimId, long UserId, string GovernorId, bool Approved, DateTime OccurredUtc) : IDomainEvent;

/// <summary>The image kinds a claim screenshot may be, told by the file's first bytes (never by its name or header).</summary>
public static class ClaimScreenshot
{
    public static string? ContentTypeOf(ReadOnlySpan<byte> b)
    {
        if (
            b.Length >= 8
            && b[0] == 0x89
            && b[1] == 0x50
            && b[2] == 0x4E
            && b[3] == 0x47
            && b[4] == 0x0D
            && b[5] == 0x0A
            && b[6] == 0x1A
            && b[7] == 0x0A
        )
            return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return "image/jpeg";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }
}

/// <summary>
/// Claims on linked governor IDs (<c>governor_claims</c>). The holder keeps the ID while a claim is open; approving moves
/// it to the claimant in one transaction (taking the claimant off any other ID they held).
/// </summary>
public sealed class GovernorClaimStore(IMySqlDb db, TimeProvider time, GovernorVerification verification, IDomainEventPublisher events)
{
    /// <summary>Letters and digits that cannot be mistaken for each other when typed into an in-game mail.</summary>
    internal const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 6;
    public const int MaxNoteLength = 300;

    private const string Select = """
        SELECT c.id AS Id, c.governor_id AS GovernorId, c.claimant_user_id AS ClaimantUserId, cu.display_name AS ClaimantName,
               c.holder_user_id AS HolderUserId, hu.display_name AS HolderName, c.code AS Code, c.note AS Note,
               c.screenshot IS NOT NULL AS HasScreenshot, c.status AS Status, c.decision_note AS DecisionNote,
               c.created_utc AS CreatedUtc, c.decided_utc AS DecidedUtc, c.method AS Method, c.attempt_id AS AttemptId, c.auto_result AS AutoResult
        FROM governor_claims c
        JOIN users cu ON cu.id = c.claimant_user_id
        LEFT JOIN users hu ON hu.id = c.holder_user_id
        """;

    public static string NewCode() => RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);

    public async Task<GovernorClaim> CreateAsync(
        string governorId,
        long claimantUserId,
        long? holderUserId,
        string? note,
        byte[] screenshot,
        string screenshotType,
        CancellationToken ct = default
    )
    {
        var (id, _) = await CreateCoreAsync(governorId, claimantUserId, holderUserId, note, screenshot, screenshotType, null, ct);
        return (await GetAsync(id, ct))!;
    }

    public async Task<string?> TryCreateAsync(
        string governorId, long claimantUserId, long? holderUserId, string? note,
        byte[] screenshot, string screenshotType, int maxOpen, CancellationToken ct)
    {
        var (_, error) = await CreateCoreAsync(governorId, claimantUserId, holderUserId, note, screenshot, screenshotType, maxOpen, ct);
        return error;
    }

    private async Task<(long Id, string? Error)> CreateCoreAsync(
        string governorId, long claimantUserId, long? holderUserId, string? note,
        byte[] screenshot, string screenshotType, int? maxOpen, CancellationToken ct)
    {
        var code = NewCode();
        const string insert =
            """
            INSERT INTO governor_claims (governor_id, claimant_user_id, holder_user_id, code, note, screenshot, screenshot_type, created_utc)
            VALUES (@governorId, @claimantUserId, @holderUserId, @code, @note, @screenshot, @screenshotType, @now);
            SELECT LAST_INSERT_ID();
            """;
        var args =
            new
            {
                governorId,
                claimantUserId,
                holderUserId,
                code,
                note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, MaxNoteLength)],
                screenshot,
                screenshotType,
                now = time.GetUtcNow().UtcDateTime,
            };

        long id = 0;
        string? error = null;
        await db.InTransactionAsync(async (conn, tx) =>
        {
            error = null;
            if (maxOpen is { } limit)
            {
                // Serialize submissions made by the same account, including requests from other app nodes.
                await conn.ExecuteScalarAsync<long>(new CommandDefinition(
                    "SELECT id FROM users WHERE id = @claimantUserId FOR UPDATE", args, tx, cancellationToken: ct));
                var open = (await conn.QueryAsync<string>(new CommandDefinition(
                    "SELECT governor_id FROM governor_claims WHERE claimant_user_id = @claimantUserId AND status = 'open'",
                    args, tx, cancellationToken: ct))).AsList();
                error = open.Contains(governorId, StringComparer.Ordinal) ? "duplicate" : open.Count >= limit ? "limit" : null;
                if (error is not null)
                    return;
            }

            id = await conn.ExecuteScalarAsync<long>(new CommandDefinition(insert, args, tx, cancellationToken: ct));
        }, ct);
        if (error is null && id > 0)
            await events.PublishAsync(new Kingshot_Utils.Features.Verification.ClaimFiled(id, claimantUserId, governorId, time.GetUtcNow().UtcDateTime), ct);
        return (id, error);
    }

    /// <summary>
    /// Files a claim proven by a rename (no screenshot): the claimant has a rename-code attempt, and the claim keeps the normal six-character
    /// code (<c>governor_claims.code</c> is <c>CHAR(6)</c>). Null with <paramref name="error"/> set (<c>duplicate</c>, <c>limit</c>) when the
    /// account already has an open claim on the ID or too many open claims.
    /// </summary>
    public async Task<(long? Id, string? Error)> TryCreateRenameClaimAsync(string governorId, long claimantUserId, long? holderUserId, int maxOpen, CancellationToken ct = default)
    {
        const string insert =
            """
            INSERT INTO governor_claims (governor_id, claimant_user_id, holder_user_id, code, screenshot, screenshot_type, method, created_utc)
            VALUES (@governorId, @claimantUserId, @holderUserId, @code, NULL, '', 'rename-code', @now);
            SELECT LAST_INSERT_ID();
            """;
        var args = new { governorId, claimantUserId, holderUserId, code = NewCode(), now = time.GetUtcNow().UtcDateTime };
        long id = 0;
        string? error = null;
        await db.InTransactionAsync(async (conn, tx) =>
        {
            error = null;
            await conn.ExecuteScalarAsync<long>(new CommandDefinition("SELECT id FROM users WHERE id = @claimantUserId FOR UPDATE", args, tx, cancellationToken: ct));
            var open = (await conn.QueryAsync<string>(new CommandDefinition(
                "SELECT governor_id FROM governor_claims WHERE claimant_user_id = @claimantUserId AND status = 'open'", args, tx, cancellationToken: ct))).AsList();
            error = open.Contains(governorId, StringComparer.Ordinal) ? "duplicate" : open.Count >= maxOpen ? "limit" : null;
            if (error is not null)
                return;
            id = await conn.ExecuteScalarAsync<long>(new CommandDefinition(insert, args, tx, cancellationToken: ct));
        }, ct);
        if (error is not null)
            return (null, error);
        await events.PublishAsync(new Kingshot_Utils.Features.Verification.ClaimFiled(id, claimantUserId, governorId, time.GetUtcNow().UtcDateTime), ct);
        return (id, null);
    }

    /// <summary>The claimant takes back their own open rename claim on an ID (a new code replaces it). Returns how many were withdrawn.</summary>
    public Task<int> WithdrawOpenRenameAsync(long claimantUserId, string governorId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE governor_claims SET status = 'withdrawn', decided_utc = @now WHERE claimant_user_id = @claimantUserId AND governor_id = @governorId AND status = 'open' AND method = 'rename-code'",
            new { claimantUserId, governorId, now = time.GetUtcNow().UtcDateTime },
            ct
        );

    /// <summary>Ties a rename claim to its attempt and records what the automatic check said (shown on the admin page).</summary>
    public Task<int> SetAttemptAsync(long id, long attemptId, CancellationToken ct = default) =>
        db.ExecuteAsync("UPDATE governor_claims SET attempt_id = @attemptId WHERE id = @id", new { id, attemptId }, ct);

    public Task<int> SetAutoResultAsync(long id, string? autoResult, CancellationToken ct = default) =>
        db.ExecuteAsync("UPDATE governor_claims SET auto_result = @autoResult WHERE id = @id", new { id, autoResult }, ct);

    public async Task<GovernorClaim?> GetAsync(long id, CancellationToken ct = default) =>
        (await QueryAsync($"{Select} WHERE c.id = @id", new { id }, ct)).FirstOrDefault();

    public Task<IReadOnlyList<GovernorClaim>> OpenAsync(CancellationToken ct = default) =>
        QueryAsync($"{Select} WHERE c.status = 'open' ORDER BY c.created_utc, c.id", null, ct);

    public Task<IReadOnlyList<GovernorClaim>> RecentDecidedAsync(int take, CancellationToken ct = default) =>
        QueryAsync($"{Select} WHERE c.status <> 'open' ORDER BY c.decided_utc DESC, c.id DESC LIMIT @take", new { take }, ct);

    /// <summary>One page of the account's own claims, newest first, counted in SQL.</summary>
    public async Task<Paged<GovernorClaim>> ForClaimantPagedAsync(long userId, PageRequest page, CancellationToken ct = default)
    {
        var total = await db.QuerySingleOrDefaultAsync<long>(
            "SELECT COUNT(*) FROM governor_claims WHERE claimant_user_id = @userId",
            new { userId },
            ct: ct
        );
        var rows = await QueryAsync(
            $"{Select} WHERE c.claimant_user_id = @userId ORDER BY (c.status = 'open') DESC, c.created_utc DESC, c.id DESC LIMIT @Size OFFSET @Offset",
            new
            {
                userId,
                Size = page.Size,
                Offset = page.Offset,
            },
            ct
        );
        return Paged<GovernorClaim>.Of(rows, total, page);
    }

    /// <summary>Approved claims that took an ID from this account since <paramref name="since"/>, newest first, at most <paramref name="take"/>.</summary>
    public Task<IReadOnlyList<GovernorClaim>> MovedAwayFromAsync(long userId, DateTime since, int take, CancellationToken ct = default) =>
        QueryAsync(
            $"{Select} WHERE c.holder_user_id = @userId AND c.status = 'approved' AND c.decided_utc >= @since ORDER BY c.decided_utc DESC LIMIT @take",
            new
            {
                userId,
                since,
                take,
            },
            ct
        );

    /// <summary>True when the account has an approved claim on the governor ID (it holds the ID by the owner's decision).</summary>
    public Task<bool> HasApprovedAsync(long userId, string governorId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM governor_claims WHERE claimant_user_id = @userId AND governor_id = @governorId AND status = 'approved')",
            new { userId, governorId },
            ct: ct
        );

    public Task<int> OpenCountForAsync(long userId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<int>(
            "SELECT COUNT(*) FROM governor_claims WHERE claimant_user_id = @userId AND status = 'open'",
            new { userId },
            ct: ct
        );

    public Task<bool> HasOpenAsync(long userId, string governorId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM governor_claims WHERE claimant_user_id = @userId AND governor_id = @governorId AND status = 'open')",
            new { userId, governorId },
            ct: ct
        );

    public async Task<(byte[] Bytes, string Type)?> ScreenshotAsync(long id, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<ShotRow>(
            "SELECT screenshot AS Bytes, screenshot_type AS Type FROM governor_claims WHERE id = @id AND screenshot IS NOT NULL",
            new { id },
            ct: ct
        )
            is { Bytes: { } bytes } row
            ? (bytes, row.Type)
            : null;

    /// <summary>
    /// Moves the ID to the claimant: whoever holds it now loses it (recorded as the holder), and the claimant's own
    /// previous player, if any, is unlinked. Returns <see cref="ClaimDecisionResult.NotOpen"/> when the claim is not open.
    /// </summary>
    public async Task<ClaimDecisionResult> ApproveAsync(long id, string? decisionNote, CancellationToken ct = default)
    {
        var result = ClaimDecisionResult.Done;
        var now = time.GetUtcNow().UtcDateTime;
        string governorId = "", grantedMethod = VerificationMethods.Claim;
        long claimant = 0;
        long? loser = null, loserRevoked = null;
        string? claimantPrevious = null;
        IReadOnlyList<long> superseded = [];
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                result = ClaimDecisionResult.Done;
                loser = loserRevoked = null;
                claimantPrevious = null;
                superseded = [];
                var claim = await conn.QuerySingleOrDefaultAsync<OpenRow>(
                    new CommandDefinition(
                        "SELECT governor_id AS GovernorId, claimant_user_id AS ClaimantUserId FROM governor_claims WHERE id = @id AND status = 'open' FOR UPDATE",
                        new { id },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (claim is not { } c)
                {
                    result = ClaimDecisionResult.NotOpen;
                    return;
                }

                var holder = await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition(
                        "SELECT user_id FROM governor_links WHERE governor_id = @g FOR UPDATE",
                        new { g = c.GovernorId },
                        tx,
                        cancellationToken: ct
                    )
                );
                claimantPrevious = await conn.ExecuteScalarAsync<string?>(
                    new CommandDefinition(
                        "SELECT governor_id FROM governor_links WHERE user_id = @u FOR UPDATE",
                        new { u = c.ClaimantUserId },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "DELETE FROM governor_links WHERE governor_id = @g OR user_id = @u",
                        new { g = c.GovernorId, u = c.ClaimantUserId },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO governor_links (user_id, governor_id, linked_utc) VALUES (@u, @g, @now)",
                        new
                        {
                            u = c.ClaimantUserId,
                            g = c.GovernorId,
                            now,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        UPDATE governor_claims SET status = 'approved', decided_utc = @now, decision_note = @note,
                            holder_user_id = @holder
                        WHERE id = @id
                        """,
                        new
                        {
                            id,
                            now,
                            note = Trim(decisionNote),
                            holder = holder == c.ClaimantUserId ? null : holder,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );

                // The previous holder's verification goes with the ID; the claimant's approved claim is their proof.
                governorId = c.GovernorId;
                claimant = c.ClaimantUserId;
                if (holder is { } h && h != c.ClaimantUserId)
                {
                    loser = h;
                    if (await verification.RevokeInTxAsync(conn, tx, h, c.GovernorId, VerificationRevokeReasons.ClaimedAway, ct))
                        loserRevoked = h;
                }

                superseded = await verification.GrantInTxAsync(conn, tx, c.ClaimantUserId, c.GovernorId, VerificationMethods.Claim, id, ct);
            },
            ct
        );

        if (result != ClaimDecisionResult.Done)
            return result;
        // Events go out after the commit.
        if (loser is { } l)
            await events.PublishAsync(new GovernorUnlinked(l, governorId, now), ct);
        if (loserRevoked is { } r)
            await events.PublishAsync(new GovernorVerificationRevoked(r, governorId, VerificationRevokeReasons.ClaimedAway, now), ct);
        if (claimantPrevious is not null && claimantPrevious != governorId)
            await events.PublishAsync(new GovernorUnlinked(claimant, claimantPrevious, now), ct);
        await verification.PublishGrantedAsync(claimant, governorId, grantedMethod, superseded, ct);
        await events.PublishAsync(new ClaimDecided(id, claimant, governorId, true, now), ct);
        return result;
    }

    public async Task<ClaimDecisionResult> RejectAsync(long id, string? decisionNote, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var changed =
            await db.ExecuteAsync(
                "UPDATE governor_claims SET status = 'rejected', decided_utc = @now, decision_note = @note WHERE id = @id AND status = 'open'",
                new
                {
                    id,
                    now,
                    note = Trim(decisionNote),
                },
                ct
            ) > 0;
        if (!changed)
            return ClaimDecisionResult.NotOpen;
        if (await db.QuerySingleOrDefaultAsync<OpenRow>("SELECT governor_id AS GovernorId, claimant_user_id AS ClaimantUserId FROM governor_claims WHERE id = @id", new { id }, ct: ct) is { } c)
            await events.PublishAsync(new ClaimDecided(id, c.ClaimantUserId, c.GovernorId, false, now), ct);
        return ClaimDecisionResult.Done;
    }

    /// <summary>The claimant takes back their own open claim.</summary>
    public async Task<bool> WithdrawAsync(long id, long claimantUserId, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE governor_claims SET status = 'withdrawn', decided_utc = @now WHERE id = @id AND claimant_user_id = @claimantUserId AND status = 'open'",
            new
            {
                id,
                claimantUserId,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        ) > 0;

    /// <summary>Deletes the screenshots of claims decided before <paramref name="before"/>. Returns how many were deleted.</summary>
    public Task<int> PruneScreenshotsAsync(DateTime before, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE governor_claims SET screenshot = NULL WHERE status <> 'open' AND screenshot IS NOT NULL AND decided_utc < @before",
            new { before },
            ct
        );

    private static string? Trim(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, MaxNoteLength)];

    private async Task<IReadOnlyList<GovernorClaim>> QueryAsync(string sql, object? param, CancellationToken ct) =>
        (await db.QueryAsync<Row>(sql, param, ct: ct))
            .Select(r => new GovernorClaim(
                r.Id,
                r.GovernorId,
                r.ClaimantUserId,
                r.ClaimantName,
                r.HolderUserId,
                r.HolderName,
                r.Code,
                r.Note,
                r.HasScreenshot,
                Enum.Parse<GovernorClaimStatus>(r.Status, ignoreCase: true),
                r.DecisionNote,
                DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc),
                r.DecidedUtc is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null,
                r.Method,
                r.AttemptId,
                r.AutoResult
            ))
            .ToList();

    private sealed class ShotRow
    {
        public byte[]? Bytes { get; set; }
        public string Type { get; set; } = "";
    }

    private sealed class OpenRow
    {
        public string GovernorId { get; set; } = "";
        public long ClaimantUserId { get; set; }
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public string GovernorId { get; set; } = "";
        public long ClaimantUserId { get; set; }
        public string? ClaimantName { get; set; }
        public long? HolderUserId { get; set; }
        public string? HolderName { get; set; }
        public string Code { get; set; } = "";
        public string? Note { get; set; }
        public bool HasScreenshot { get; set; }
        public string Status { get; set; } = "";
        public string? DecisionNote { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? DecidedUtc { get; set; }
        public string Method { get; set; } = "screenshot";
        public long? AttemptId { get; set; }
        public string? AutoResult { get; set; }
    }
}
