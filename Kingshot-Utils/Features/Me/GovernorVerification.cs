using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using MySqlConnector;

namespace Kingshot_Utils.Features.Me;

public static class VerificationMethods
{
    public const string Claim = "claim", RenameCode = "rename-code", Screenshot = "screenshot", Owner = "owner";

    public static readonly IReadOnlyList<string> All = [Claim, RenameCode, Screenshot, Owner];

    public static bool IsKnown(string? method) => method is not null && All.Contains(method, StringComparer.Ordinal);
}

public static class VerificationRevokeReasons
{
    public const string ClaimedAway = "claimed-away", Superseded = "superseded", Owner = "owner";

    public static readonly IReadOnlyList<string> All = [ClaimedAway, Superseded, Owner];

    public static bool IsKnown(string? reason) => reason is not null && All.Contains(reason, StringComparer.Ordinal);
}

public sealed record VerificationInfo(string GovernorId, string Method, long? SourceClaimId, DateTimeOffset VerifiedUtc);

/// <summary>
/// "Verified" as a fact of its own (<c>governor_verifications</c>): the account proved it controls the governor ID. It counts
/// only while the row is not revoked and the pair is the account's current <c>governor_links</c> row.
/// </summary>
public interface IGovernorVerification
{
    /// <summary>True when a row exists for the pair, <c>revoked_utc IS NULL</c>, and the pair is the account's current link.</summary>
    Task<bool> IsVerifiedAsync(long userId, string governorId, CancellationToken ct = default);

    /// <summary>The verification of the account's current link; null when it is not verified.</summary>
    Task<VerificationInfo?> GetAsync(long userId, CancellationToken ct = default);

    /// <summary>
    /// Idempotent upsert on (user, governor): inserts, or replaces the method and source claim, sets verified_utc to now and clears
    /// the revoked columns. Every other account's active row for the same ID is revoked as <c>superseded</c>. Raises
    /// <see cref="GovernorVerified"/> after the commit, also when an existing row only changed its method.
    /// </summary>
    Task GrantAsync(long userId, string governorId, string method, long? sourceClaimId = null, CancellationToken ct = default);

    /// <summary>Sets revoked_utc and the reason (claimed-away, superseded or owner). A no-op when there is no active row. Raises <see cref="GovernorVerificationRevoked"/>.</summary>
    Task RevokeAsync(long userId, string governorId, string reason, CancellationToken ct = default);
}

public sealed class GovernorVerification(IMySqlDb db, IDomainEventPublisher events, TimeProvider time) : IGovernorVerification
{
    private const string Current = """
        FROM governor_verifications v
        JOIN governor_links l ON l.user_id = v.user_id AND l.governor_id = v.governor_id
        WHERE v.user_id = @userId AND v.revoked_utc IS NULL
        """;

    public Task<bool> IsVerifiedAsync(long userId, string governorId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<bool>(
            $"SELECT EXISTS (SELECT 1 {Current} AND v.governor_id = @governorId)",
            new { userId, governorId },
            readOnly: true,
            ct: ct
        );

    public async Task<VerificationInfo?> GetAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            $"SELECT v.governor_id AS GovernorId, v.method AS Method, v.source_claim_id AS SourceClaimId, v.verified_utc AS VerifiedUtc {Current}",
            new { userId },
            readOnly: true,
            ct: ct
        );
        return row is null
            ? null
            : new VerificationInfo(
                row.GovernorId,
                row.Method,
                row.SourceClaimId,
                new DateTimeOffset(DateTime.SpecifyKind(row.VerifiedUtc, DateTimeKind.Utc))
            );
    }

    public async Task GrantAsync(long userId, string governorId, string method, long? sourceClaimId = null, CancellationToken ct = default)
    {
        var superseded = new List<long>();
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                superseded.Clear();
                superseded.AddRange(await GrantInTxAsync(conn, tx, userId, governorId, method, sourceClaimId, ct));
            },
            ct
        );
        await PublishGrantedAsync(userId, governorId, method, superseded, ct);
    }

    public async Task RevokeAsync(long userId, string governorId, string reason, CancellationToken ct = default)
    {
        var revoked = false;
        await db.InTransactionAsync(async (conn, tx) => revoked = await RevokeInTxAsync(conn, tx, userId, governorId, reason, ct), ct);
        if (revoked)
            await events.PublishAsync(new GovernorVerificationRevoked(userId, governorId, reason, Now), ct);
    }

    /// <summary>
    /// <see cref="GrantAsync"/> inside the caller's transaction. Returns the accounts whose active row for the ID was revoked as
    /// <c>superseded</c>; the caller publishes the events after the commit with <see cref="PublishGrantedAsync"/>.
    /// </summary>
    internal async Task<IReadOnlyList<long>> GrantInTxAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        string governorId,
        string method,
        long? sourceClaimId,
        CancellationToken ct
    )
    {
        if (!VerificationMethods.IsKnown(method))
            throw new ArgumentException($"Unknown verification method '{method}'.", nameof(method));
        ArgumentException.ThrowIfNullOrWhiteSpace(governorId);
        var now = Now;

        var others = (
            await conn.QueryAsync<long>(
                new CommandDefinition(
                    "SELECT user_id FROM governor_verifications WHERE governor_id = @governorId AND user_id <> @userId AND revoked_utc IS NULL FOR UPDATE",
                    new { governorId, userId },
                    tx,
                    cancellationToken: ct
                )
            )
        ).AsList();
        if (others.Count > 0)
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE governor_verifications SET revoked_utc = @now, revoked_reason = @reason
                    WHERE governor_id = @governorId AND user_id <> @userId AND revoked_utc IS NULL
                    """,
                    new
                    {
                        now,
                        reason = VerificationRevokeReasons.Superseded,
                        governorId,
                        userId,
                    },
                    tx,
                    cancellationToken: ct
                )
            );

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO governor_verifications (user_id, governor_id, method, source_claim_id, verified_utc)
                VALUES (@userId, @governorId, @method, @sourceClaimId, @now)
                ON DUPLICATE KEY UPDATE method = VALUES(method), source_claim_id = VALUES(source_claim_id),
                    verified_utc = VALUES(verified_utc), revoked_utc = NULL, revoked_reason = NULL
                """,
                new
                {
                    userId,
                    governorId,
                    method,
                    sourceClaimId,
                    now,
                },
                tx,
                cancellationToken: ct
            )
        );
        return others;
    }

    /// <summary><see cref="RevokeAsync"/> inside the caller's transaction; true when an active row was revoked (the caller then publishes <see cref="GovernorVerificationRevoked"/>).</summary>
    internal async Task<bool> RevokeInTxAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        string governorId,
        string reason,
        CancellationToken ct
    )
    {
        if (!VerificationRevokeReasons.IsKnown(reason))
            throw new ArgumentException($"Unknown revoke reason '{reason}'.", nameof(reason));
        return await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE governor_verifications SET revoked_utc = @now, revoked_reason = @reason
                    WHERE user_id = @userId AND governor_id = @governorId AND revoked_utc IS NULL
                    """,
                    new
                    {
                        now = Now,
                        reason,
                        userId,
                        governorId,
                    },
                    tx,
                    cancellationToken: ct
                )
            ) > 0;
    }

    /// <summary>Publishes what <see cref="GrantInTxAsync"/> did, once its transaction committed.</summary>
    internal async Task PublishGrantedAsync(long userId, string governorId, string method, IReadOnlyList<long> superseded, CancellationToken ct)
    {
        foreach (var other in superseded)
            await events.PublishAsync(new GovernorVerificationRevoked(other, governorId, VerificationRevokeReasons.Superseded, Now), ct);
        await events.PublishAsync(new GovernorVerified(userId, governorId, method, Now), ct);
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public string GovernorId { get; set; } = "";
        public string Method { get; set; } = "";
        public long? SourceClaimId { get; set; }
        public DateTime VerifiedUtc { get; set; }
    }
}
