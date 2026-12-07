using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Verification;

/// <summary>The values of <c>verification_attempts.method</c> (the same names <see cref="Me.VerificationMethods"/> uses for the grant).</summary>
public static class AttemptMethods
{
    public const string RenameCode = "rename-code", Screenshot = "screenshot";
}

/// <summary>The values of <c>verification_attempts.status</c>.</summary>
public static class AttemptStatuses
{
    public const string Open = "open", Passed = "passed", Failed = "failed", Review = "review", Expired = "expired", Cancelled = "cancelled";
}

/// <summary>The values of <c>verification_attempts.last_result</c> (what the latest check found).</summary>
public static class AttemptResults
{
    public const string NameMissing = "name-missing",
        NotFresh = "not-fresh",
        ApiDown = "api-down",
        NotFound = "not-found",
        IdMismatch = "id-mismatch",
        CodeMissing = "code-missing",
        Unreadable = "unreadable",
        Refused = "refused";
}

/// <summary>One code a player asked for. <see cref="UserName"/> and <see cref="StoredName"/> are filled only for the admin list.</summary>
public sealed record VerificationAttempt(
    long Id,
    long UserId,
    string GovernorId,
    string Method,
    string Code,
    string Status,
    long? ClaimId,
    int Checks,
    DateTime? LastCheckUtc,
    string? LastResult,
    string? FlagsJson,
    DateTime CreatedUtc,
    DateTime ExpiresUtc,
    DateTime? DecidedUtc,
    string? DecidedBy,
    string? UserName = null
)
{
    public bool IsOpen => Status == AttemptStatuses.Open;
}

public enum StartState
{
    /// <summary>A new code was made.</summary>
    Started,

    /// <summary>The player already had an open code; it is returned unchanged.</summary>
    Existing,

    /// <summary><c>verify.enabled</c> is off.</summary>
    Disabled,

    /// <summary><c>verify.rename.enabled</c> is off.</summary>
    RenameOff,

    /// <summary>The account has no linked player (and none was named).</summary>
    NotLinked,

    AlreadyVerified,

    /// <summary>The daily limit of new codes is used (see <see cref="StartResult.RetryMinutes"/>).</summary>
    RateLimited,

    /// <summary>The named ID is free or already the account's own: link it normally.</summary>
    NotHeld,

    /// <summary>Claims are switched off or have no contact player (the owner's claim settings).</summary>
    ClaimsOff,

    /// <summary>The account has too many open claims, or already has one on this ID.</summary>
    ClaimLimit,
}

public sealed record StartResult(StartState State, VerificationAttempt? Attempt = null, int? RetryMinutes = null);

public enum CheckState
{
    /// <summary>The name holds the code; the account is verified.</summary>
    Passed,

    /// <summary>The name holds the code on an ID another account holds; the owner decides (the claim is queued).</summary>
    PassedForOwner,

    /// <summary>The name holds the code, but settings refuse to move an ID a verified account holds.</summary>
    Refused,

    NameMissing,
    NotFresh,
    ApiDown,
    NotFound,

    /// <summary>All the checks of this code are used.</summary>
    UsedUp,

    Expired,
    RateLimited,

    /// <summary>No open attempt of this account with that id (or the link changed).</summary>
    NotOpen,

    Disabled,
    RenameOff,
}

/// <param name="SeenName">The name read, for the "we read your name as" line; null when the player's data hides it (an opted-out player's name is shown to the player themself only because they just typed it, never stored).</param>
public sealed record CheckOutcome(
    CheckState State,
    VerificationAttempt? Attempt,
    string? SeenName = null,
    int? RetrySeconds = null,
    int? RetryMinutes = null,
    int ChecksLeft = 0
);

public enum ReviewResult
{
    Done,
    NotInReview,
}

/// <summary>A code that was asked for was approved, rejected or passed. Raised after the database commit.</summary>
public sealed record VerificationAttemptPassed(long UserId, string GovernorId, string Method, DateTime OccurredUtc) : IDomainEvent;

public sealed record VerificationAttemptFailed(long UserId, string GovernorId, string Reason, DateTime OccurredUtc) : IDomainEvent;

/// <summary>An attempt now waits for the owner (status <c>review</c>): raised by the screenshot path.</summary>
public sealed record VerificationNeedsReview(long AttemptId, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A claim was filed (by screenshot or by rename); raised by <c>GovernorClaimStore</c> after the insert commits.</summary>
public sealed record ClaimFiled(long ClaimId, long UserId, string GovernorId, DateTime OccurredUtc) : IDomainEvent;
