using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Eligibility;

/// <inheritdoc />
/// <remarks>
/// A singleton, so background jobs and the other singleton services can use it; <see cref="EvaluateAsync"/> finds the request's
/// <see cref="IMeAccessor"/> through the HTTP context. Everything it reads is stored data: it makes no MightPulse call.
/// </remarks>
public sealed class EligibilityService(
    EligibilityRuleStore rules,
    GovernorFactsReader factsReader,
    SafeSiteSettings siteSettings,
    SettingsSnapshot settingsNow,
    IHttpContextAccessor http
) : IEligibility
{
    // "Fix this first": the order reasons are reported in, and the first of them decides NextStep.
    private static readonly EligibilityReason[] Priority =
    [
        EligibilityReason.ActionOff,
        EligibilityReason.SignedOut,
        EligibilityReason.NoGovernorLinked,
        EligibilityReason.NotVerified,
        EligibilityReason.NotYourGovernor,
        EligibilityReason.GovernorNotFound,
        EligibilityReason.RoleTooLow,
        EligibilityReason.OutOfScopeKingdom,
        EligibilityReason.OutOfScopeAlliance,
        EligibilityReason.DataUnknownDenied,
    ];

    public async Task<EligibilityDecision> EvaluateAsync(EligibilityRequest request, CancellationToken ct = default)
    {
        var accessor = http.HttpContext?.RequestServices.GetService<IMeAccessor>();
        var me = accessor is null ? MeContext.Anonymous : await accessor.GetAsync(ct);
        return await EvaluateForAsync(request, me, ct);
    }

    public Task<EligibilityDecision> EvaluateForAsync(EligibilityRequest request, MeContext me, CancellationToken ct = default) =>
        DecideAsync(request, me, visitorChecks: true, ct);

    public Task<EligibilityDecision> EvaluateTargetAsync(EligibilityRequest request, CancellationToken ct = default) =>
        DecideAsync(request, MeContext.Anonymous, visitorChecks: false, ct);

    private async Task<EligibilityDecision> DecideAsync(EligibilityRequest request, MeContext me, bool visitorChecks, CancellationToken ct)
    {
        var rule = await rules.GetAsync(request.ActionKey, ct);
        var my = me.Governor?.GovernorId;
        var target = request.GovernorId ?? my;
        var governorId = target ?? "";
        if (rule is not { Enabled: true })
            return Refuse([EligibilityReason.ActionOff], governorId);

        // The site owner may always act, whichever cookie they hold and whoever the target is; only a switched-off action stops them.
        if (visitorChecks && me.Visitor == MeVisitor.Owner)
            return new EligibilityDecision(true, [], EligibilityStep.None, false, governorId);

        var reasons = new HashSet<EligibilityReason>();
        var isOwn = target is not null && target == my;
        var unverified = false;

        // Who: level, then ownership.
        if (visitorChecks && target is not null && rule.OwnOnly && !isOwn)
            reasons.Add(EligibilityReason.NotYourGovernor);
        var needed = isOwn || target is null ? rule.Min : rule.OtherMin;
        if (!visitorChecks)
        {
            // Target data only: the registrant's identity is not asked again.
        }
        else if (needed > VerificationLevel.None && !me.IsSignedIn)
            reasons.Add(EligibilityReason.SignedOut);
        else if (needed >= VerificationLevel.Linked && me.Governor is null)
            reasons.Add(EligibilityReason.NoGovernorLinked);
        else if (needed == VerificationLevel.Verified && me.Level < VerificationLevel.Verified)
            reasons.Add(EligibilityReason.NotVerified);
        var levelBlocked = reasons.Overlaps([EligibilityReason.SignedOut, EligibilityReason.NoGovernorLinked, EligibilityReason.NotVerified]);

        // Role: a strong verification and a known role of at least min_role. A role that cannot be read is "unknown data".
        var unknown = false;
        if (visitorChecks && rule.MinRole is { } minRole && !levelBlocked)
        {
            if (!IsStrong(me))
                reasons.Add(EligibilityReason.RoleTooLow);
            else if (me.Role == AllianceRole.Unknown)
                unknown = true;
            else if ((int)me.Role < minRole)
                reasons.Add(EligibilityReason.RoleTooLow);
        }

        // Where: the scope, against what is known about the target.
        int? scopeKid = null;
        if (!string.Equals(rule.Scope, EligibilityRule.Anyone, StringComparison.Ordinal))
        {
            var facts = request.Facts ?? await FactsForAsync(target, isOwn, me, ct);
            if (facts is { Found: false })
                reasons.Add(EligibilityReason.GovernorNotFound);
            else
            {
                var (verdict, kid) = await CheckScopeAsync(rule, facts, me, ct);
                scopeKid = kid;
                switch (verdict)
                {
                    case ScopeVerdict.OutOfKingdom:
                        reasons.Add(EligibilityReason.OutOfScopeKingdom);
                        break;
                    case ScopeVerdict.OutOfAlliance:
                        reasons.Add(EligibilityReason.OutOfScopeAlliance);
                        break;
                    case ScopeVerdict.Unknown:
                        unknown = true;
                        break;
                }
            }
        }

        if (unknown)
        {
            if (rule.DenyUnknown)
                reasons.Add(EligibilityReason.DataUnknownDenied);
            else
                unverified = true;
        }

        if (reasons.Count == 0)
            return new EligibilityDecision(true, [], EligibilityStep.None, unverified, governorId);
        return Refuse(Priority.Where(reasons.Contains).ToList(), governorId, rule.MinRole, scopeKid);
    }

    private static EligibilityDecision Refuse(IReadOnlyList<EligibilityReason> reasons, string governorId, int? minRole = null, int? scopeKid = null) =>
        new(false, reasons, StepFor(reasons[0]), false, governorId, minRole, scopeKid);

    private static EligibilityStep StepFor(EligibilityReason first) =>
        first switch
        {
            EligibilityReason.SignedOut => EligibilityStep.SignIn,
            EligibilityReason.NoGovernorLinked => EligibilityStep.Link,
            EligibilityReason.NotVerified => EligibilityStep.Verify,
            EligibilityReason.RoleTooLow => EligibilityStep.ContactOfficer,
            _ => EligibilityStep.None,
        };

    /// <summary>The same test <see cref="IMeAccessor.IsStrong"/> applies (this class is a singleton, the accessor is per request).</summary>
    private bool IsStrong(MeContext me) =>
        me.Level == VerificationLevel.Verified
        && me.VerificationMethod is { } method
        && MeRoles.ParseMethods(settingsNow.Current.MeOfficerMethods).Contains(method);

    private async Task<GovernorFacts?> FactsForAsync(string? target, bool isOwn, MeContext me, CancellationToken ct)
    {
        if (target is null)
            return null;
        if (isOwn && me.Governor is { } g)
        {
            if (g.OptedOut)
                return GovernorFactsReader.OptedOutFacts;
            if (g.Kid is not null)
                return new GovernorFacts(true, g.Kid, me.Alliance?.Aid, me.Alliance?.Tag, false);
        }
        return await factsReader.ReadAsync(target, ct);
    }

    private enum ScopeVerdict
    {
        Pass,
        OutOfKingdom,
        OutOfAlliance,
        Unknown,
    }

    private async Task<(ScopeVerdict Verdict, int? Kid)> CheckScopeAsync(EligibilityRule rule, GovernorFacts? facts, MeContext me, CancellationToken ct)
    {
        // An opted-out player is never refused for it: their name and alliance are simply not known, so the unknown policy applies.
        if (facts is null or { OptedOut: true })
            return (ScopeVerdict.Unknown, null);

        switch (rule.Scope)
        {
            case EligibilityRule.HomeKingdom or EligibilityRule.HomeAlliances:
            {
                var site = await siteSettings.GetAsync(ct);
                if (site.HomeKingdomId is not > 0)
                    return (ScopeVerdict.Pass, null); // no home kingdom set: everyone, as the old gate did
                var home = site.HomeKingdomId.Value;
                if (facts.Kid is not { } kid)
                    return (ScopeVerdict.Unknown, home);
                if (kid != home)
                    return (ScopeVerdict.OutOfKingdom, home);
                if (rule.Scope == EligibilityRule.HomeKingdom)
                    return (ScopeVerdict.Pass, home);
                var tags = new HashSet<string>(rule.AllianceTags, StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(site.HomeAllianceTag))
                    tags.Add(site.HomeAllianceTag.Trim());
                if (tags.Count == 0 || facts.AllianceTag is { } tag && tags.Contains(tag.Trim()))
                    return (ScopeVerdict.Pass, home);
                return (ScopeVerdict.OutOfAlliance, home);
            }
            case EligibilityRule.MyKingdom:
            {
                if (me.Kingdom?.Kid is not { } mine || facts.Kid is not { } kid)
                    return (ScopeVerdict.Unknown, me.Kingdom?.Kid);
                return (kid == mine ? ScopeVerdict.Pass : ScopeVerdict.OutOfKingdom, mine);
            }
            case EligibilityRule.MyAlliance:
            {
                if (me.Alliance?.Aid is not { } mine)
                    return (me.Governor?.Kid is null ? ScopeVerdict.Unknown : ScopeVerdict.OutOfAlliance, null); // no data yet, or no alliance
                if (facts.Aid is not { } aid)
                    return (facts.Kid is null && facts.AllianceTag is null ? ScopeVerdict.Unknown : ScopeVerdict.OutOfAlliance, null);
                return (aid == mine ? ScopeVerdict.Pass : ScopeVerdict.OutOfAlliance, null);
            }
            default:
                return (ScopeVerdict.Pass, null);
        }
    }

    public async Task<IReadOnlyList<LadderStep>> DescribeLadderAsync(CancellationToken ct = default)
    {
        var on = (await rules.ListAsync(ct)).Where(r => r.Enabled).ToList();
        var officer = on.Where(r => r.MinRole is not null).ToList();
        var rest = on.Where(r => r.MinRole is null).ToList();
        return
        [
            new LadderStep("link", rest.Where(r => r.Min == VerificationLevel.Linked).Select(r => r.ActionKey).ToList()),
            new LadderStep("verify", rest.Where(r => r.Min == VerificationLevel.Verified).Select(r => r.ActionKey).ToList()),
            new LadderStep("officer", officer.Select(r => r.ActionKey).ToList(), officer.Count == 0 ? null : officer.Min(r => r.MinRole)),
        ];
    }
}
