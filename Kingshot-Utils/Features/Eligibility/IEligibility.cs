namespace Kingshot_Utils.Features.Eligibility;

/// <summary>
/// One rule for "may this visitor do that": register codes, redeem, claim all, sign up, run an officer action. The rows live in
/// <c>eligibility_rules</c> and are edited on /admin/eligibility. Every caller asks here, so the Home card, /gift-codes/me and the
/// server check on a POST cannot disagree.
/// </summary>
public interface IEligibility
{
    /// <summary>Decides for the visitor of the current request (anonymous when there is none).</summary>
    Task<EligibilityDecision> EvaluateAsync(EligibilityRequest request, CancellationToken ct = default);

    /// <summary>Decides for an explicit <see cref="Me.MeContext"/>: jobs (pass <c>MeContext.Anonymous</c>), tests, and users who are not the current request.</summary>
    Task<EligibilityDecision> EvaluateForAsync(EligibilityRequest request, Me.MeContext me, CancellationToken ct = default);

    /// <summary>
    /// Only the target-data constraints of the rule (action on, player found, kingdom and alliance scope, unknown-data policy): none of the
    /// requesting visitor's identity (sign-in, link, verification, role, own ID). For background re-checks of someone who registered earlier.
    /// </summary>
    Task<EligibilityDecision> EvaluateTargetAsync(EligibilityRequest request, CancellationToken ct = default);

    /// <summary>The three ladder rungs as the live rules describe them, for <c>K/_VerificationLadder</c>.</summary>
    Task<IReadOnlyList<LadderStep>> DescribeLadderAsync(CancellationToken ct = default);
}
