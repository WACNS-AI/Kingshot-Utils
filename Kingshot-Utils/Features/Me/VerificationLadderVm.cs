namespace Kingshot_Utils.Features.Me;

/// <summary>
/// What <c>K/_VerificationLadder</c> shows. <see cref="Unlocks"/> may carry the text of each step's "unlocks" line (keys
/// <c>link</c>, <c>verify</c>, <c>officer</c>) once it is generated from the live eligibility rules; a missing key uses the resource text.
/// </summary>
public sealed record VerificationLadderVm(
    MeContext? Me,
    bool IsOfficer,
    bool Loading = false,
    string? PrefillGovernorId = null,
    int? StaleDays = null,
    string SignInUrl = "/signin",
    string LinkAction = "/account/player?from=ladder",
    string VerifyUrl = "/account#acct-player",
    IReadOnlyDictionary<string, string>? Unlocks = null
)
{
    public static VerificationLadderVm Skeleton => new(null, false, Loading: true);

    public static VerificationLadderVm For(MeContext me, IMeAccessor accessor, DateTimeOffset now, string? prefillGovernorId = null) =>
        new(
            me,
            accessor.IsOfficer(me),
            PrefillGovernorId: prefillGovernorId ?? me.Governor?.GovernorId,
            StaleDays: me.DataStale && me.Governor?.DataTime is { } at ? Math.Max(1, (int)(now - at).TotalDays) : null
        );
}
