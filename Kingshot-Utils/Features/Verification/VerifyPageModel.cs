using Kingshot_Utils.Features.Me;

namespace Kingshot_Utils.Features.Verification;

/// <summary>What <c>/account/verify</c> draws. <see cref="State"/> picks the card; <see cref="Message"/> is the result of the last press (a localised line).</summary>
public sealed record VerifyPageModel(
    string State,
    string? GovernorId,
    string? Nickname,
    VerificationInfo? Verified,
    VerificationAttempt? Attempt,
    int MaxChecks,
    int PollSeconds,
    int TtlMinutes,
    string StepsText,
    VerifyMessage? Message,
    bool OptedOut,
    bool RenameOn,
    string? ClaimGovernorId
)
{
    public const string SignedOut = "signedout",
        NotLinked = "notlinked",
        Verified_ = "verified",
        Off = "off",
        Ready = "ready",
        Code = "code";
}

/// <summary>One answer to show: <see cref="Kind"/> is ok, info or error; <see cref="Done"/> ends the automatic checks (the page reloads to show the new state).</summary>
public sealed record VerifyMessage(string Kind, string Text, bool Done, int Checks, int MaxChecks, int? RetrySeconds);
