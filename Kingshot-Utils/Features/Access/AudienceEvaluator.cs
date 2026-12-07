using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Plans;

namespace Kingshot_Utils.Features.Access;

/// <summary>What the evaluator needs to know about a visitor. Built from <see cref="MeContext"/>; the admin page builds synthetic ones to show "effective for".</summary>
/// <param name="PlanRank">The visitor's effective plan rank; only read when the audience has a plan suffix and the visitor is signed in.</param>
/// <param name="Strong">Verified by a method that counts for officer gates (<c>me.officer_methods</c>).</param>
/// <param name="Officer">Strong, and a role at or above <c>me.officer_min_rank</c>.</param>
public sealed record AudienceSubject(
    bool IsOwner,
    bool IsSignedIn,
    VerificationLevel Level,
    bool Strong,
    bool Officer,
    bool RoleKnown,
    int OfficerMinRank,
    int PlanRank
)
{
    public static AudienceSubject SignedOut(int officerMinRank = 4) => new(false, false, VerificationLevel.None, false, false, false, officerMinRank, 0);

    public static AudienceSubject SignedInUser(int planRank, int officerMinRank = 4) =>
        new(false, true, VerificationLevel.None, false, false, false, officerMinRank, planRank);

    public static AudienceSubject VerifiedUser(int planRank, int officerMinRank = 4) =>
        new(false, true, VerificationLevel.Verified, true, false, true, officerMinRank, planRank);
}

/// <summary>The one function that turns an audience and a visitor into a gate (section 6.2 of the access spec). No I/O.</summary>
public static class AudienceEvaluator
{
    /// <param name="requiredPlan">The plan named by the suffix, or null when there is none or the plan no longer exists (the suffix is then ignored).</param>
    public static FeatureGate Evaluate(FeatureAudience audience, AudienceSubject who, Plan? requiredPlan)
    {
        if (audience.Level == AudienceLevel.Off)
        {
            return new FeatureGate.Hidden();
        }

        if (who.IsOwner)
        {
            return new FeatureGate.Allowed();
        }

        if (audience.Level == AudienceLevel.Owner && audience.PlanKey is not null)
        {
            return EvaluateLegacyPlan(who, requiredPlan);
        }

        var plan = audience.PlanKey is null ? null : requiredPlan;
        // A plan only counts for a signed-in visitor: it always asks an anonymous one to sign in first.
        if (plan is not null && who.IsSignedIn && who.PlanRank >= plan.Rank)
        {
            return new FeatureGate.Allowed();
        }

        var alsoPlan = plan is not null && who.IsSignedIn ? plan.Name : null;
        var failed = ByLevel(audience.Level, who);
        return failed is FeatureGate.Allowed or FeatureGate.Hidden ? failed : failed with { AlsoPlanName = alsoPlan };
    }

    /// <summary>The gate for the level alone, ignoring any plan.</summary>
    private static FeatureGate ByLevel(AudienceLevel level, AudienceSubject who)
    {
        switch (level)
        {
            case AudienceLevel.Everyone:
                return new FeatureGate.Allowed();
            case AudienceLevel.Preview:
                return who.IsSignedIn ? new FeatureGate.Allowed() : new FeatureGate.Preview();
            case AudienceLevel.SignedIn:
                return who.IsSignedIn ? new FeatureGate.Allowed() : new FeatureGate.NeedsSignIn();
            case AudienceLevel.Verified:
                return Ladder(who) ?? new FeatureGate.Allowed();
            case AudienceLevel.Officer:
                if (Ladder(who) is { } below)
                {
                    return below;
                }

                if (who.Officer)
                {
                    return new FeatureGate.Allowed();
                }

                return new FeatureGate.NeedsRole(who.OfficerMinRank, WeakMethod: !who.Strong, RoleUnknown: who.Strong && !who.RoleKnown);
            default:
                return new FeatureGate.Hidden();
        }
    }

    /// <summary>The first rung the visitor has not reached (sign in, link, verify), or null when they are verified.</summary>
    private static FeatureGate? Ladder(AudienceSubject who) =>
        !who.IsSignedIn ? new FeatureGate.NeedsSignIn()
        : who.Level == VerificationLevel.None ? new FeatureGate.NeedsLink()
        : who.Level == VerificationLevel.Linked ? new FeatureGate.NeedsVerification()
        : null;

    /// <summary>The plan-only rule of a legacy <c>plan:key</c> audience (owner level plus a plan): anonymous asks to sign in, a signed-in user without the plan sees the plan, a deleted plan is owner-only.</summary>
    private static FeatureGate EvaluateLegacyPlan(AudienceSubject who, Plan? requiredPlan)
    {
        if (who.IsOwner)
        {
            return new FeatureGate.Allowed();
        }

        if (requiredPlan is null)
        {
            return new FeatureGate.Hidden();
        }

        if (!who.IsSignedIn)
        {
            return new FeatureGate.NeedsSignIn();
        }

        return who.PlanRank >= requiredPlan.Rank ? new FeatureGate.Allowed() : new FeatureGate.NeedsPlan(requiredPlan.Name);
    }
}
