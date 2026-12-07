namespace Kingshot_Utils.Features.Eligibility;

/// <summary>
/// What is being asked. <see cref="GovernorId"/> is the player the action is about (null: the visitor's own linked governor).
/// <see cref="Facts"/> is optional: a caller that already looked the player up passes what it saw. When there is no
/// <see cref="GovernorId"/>, the facts describe the target alliance (its kingdom, ID and tag), as for officer actions.
/// </summary>
public sealed record EligibilityRequest(string ActionKey, string? GovernorId, GovernorFacts? Facts = null);

/// <summary>What a caller (or the stored copy) knows about the target. A null <c>Kid</c> means the kingdom is not known.</summary>
public sealed record GovernorFacts(bool Found, int? Kid, long? Aid, string? AllianceTag, bool OptedOut);

public enum EligibilityReason
{
    SignedOut,
    NoGovernorLinked,
    NotVerified,
    NotYourGovernor,
    GovernorNotFound,
    OutOfScopeKingdom,
    OutOfScopeAlliance,
    RoleTooLow,
    ActionOff,
    DataUnknownDenied,
}

public enum EligibilityStep
{
    None,
    SignIn,
    Link,
    Verify,
    ContactOfficer,
}

/// <param name="Reasons">Empty when allowed; ordered by "fix this first".</param>
/// <param name="Unverified">Allowed only because the player's data was unknown and the rule says <c>allow</c> then.</param>
/// <param name="GovernorId">The governor the decision is about ("" when there is none).</param>
/// <param name="MinRole">The role a <see cref="EligibilityReason.RoleTooLow"/> refusal asks for (the <c>{0}</c> of its text).</param>
/// <param name="ScopeKid">The kingdom an <see cref="EligibilityReason.OutOfScopeKingdom"/> refusal names.</param>
public sealed record EligibilityDecision(
    bool Allowed,
    IReadOnlyList<EligibilityReason> Reasons,
    EligibilityStep NextStep,
    bool Unverified,
    string GovernorId,
    int? MinRole = null,
    int? ScopeKid = null
)
{
    public EligibilityReason? First => Reasons.Count > 0 ? Reasons[0] : null;

    public bool Has(EligibilityReason reason) => Reasons.Contains(reason);

    /// <summary>The <c>{0}</c> of <c>Eligibility.Reason.&lt;reason&gt;</c>: the role for <c>RoleTooLow</c>, the kingdom for <c>OutOfScopeKingdom</c>, else 0.</summary>
    public int ArgFor(EligibilityReason reason) =>
        reason switch
        {
            EligibilityReason.RoleTooLow => MinRole ?? 0,
            EligibilityReason.OutOfScopeKingdom => ScopeKid ?? 0,
            _ => 0,
        };
}

/// <summary>One rung of the verification ladder as the live rules describe it: which actions it unlocks (in rule order).</summary>
/// <param name="Id"><c>link</c>, <c>verify</c> or <c>officer</c> (the keys of <c>VerificationLadderVm.Unlocks</c>).</param>
/// <param name="MinRole">For the officer rung: the lowest role any listed rule asks for.</param>
public sealed record LadderStep(string Id, IReadOnlyList<string> ActionKeys, int? MinRole = null);

/// <summary>Action keys. Siblings may add their own (a rule row must exist for each).</summary>
public static class EligibilityActions
{
    public const string GiftCodesRegister = "giftcodes.register";
    public const string GiftCodesRedeemNow = "giftcodes.redeem-now";
    public const string GiftCodesClaimAll = "giftcodes.claim-all";
    public const string GiftCodesAutoRedeem = "giftcodes.auto-redeem";
    public const string GiftCodesAllianceRedeem = "giftcodes.alliance-redeem";
    public const string SignupsJoin = "signups.join";
    public const string SignupsManage = "signups.manage";

    /// <summary>The keys seeded by <c>EligibilityRuleStore</c>, in display order.</summary>
    public static readonly IReadOnlyList<string> Seeded =
    [
        GiftCodesRegister,
        GiftCodesRedeemNow,
        GiftCodesClaimAll,
        GiftCodesAutoRedeem,
        GiftCodesAllianceRedeem,
        SignupsJoin,
        SignupsManage,
    ];
}
