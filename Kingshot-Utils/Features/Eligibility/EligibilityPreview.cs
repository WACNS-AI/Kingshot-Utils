using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;

namespace Kingshot_Utils.Features.Eligibility;

/// <summary>"Preview this rule" on /admin/eligibility: the decision for a made-up visitor, from stored data only.</summary>
public sealed record EligibilityPreviewResult(string As, string? GovernorId, string? Target, EligibilityDecision Decision, bool PlayerKnown);

public sealed class EligibilityPreview(IEligibility eligibility, GovernorFactsReader reader, SafeSiteSettings siteSettings)
{
    public static readonly IReadOnlyList<string> Visitors = ["visitor", "linked", "verified"];

    /// <summary>
    /// <paramref name="governorId"/> is the visitor's own player (ignored for "visitor"); <paramref name="target"/> is the player the action
    /// is about (blank: their own). "verified" is verified by the owner, which counts as a strong method.
    /// </summary>
    public async Task<EligibilityPreviewResult> RunAsync(string actionKey, string visitorKind, string? governorId, string? target, CancellationToken ct = default)
    {
        var kind = Visitors.Contains(visitorKind) ? visitorKind : "visitor";
        var own = kind == "visitor" || !IdParsing.TryParseGovernorId(governorId, out var parsed) ? null : parsed;
        var other = IdParsing.TryParseGovernorId(target, out var t) ? t : null;
        var request = new EligibilityRequest(actionKey, other);
        if (kind == "visitor" || own is null)
            return new EligibilityPreviewResult(kind, own, other, await eligibility.EvaluateForAsync(request, MeContext.Anonymous, ct), false);

        var s = await siteSettings.GetAsync(ct);
        var dto = await reader.ReadPlayerAsync(own, ct);
        var ownKid = dto?.Kid is > 0 and <= int.MaxValue ? (int)dto.Kid : (int?)null;
        MeAlliance? alliance = null;
        var role = AllianceRole.Unknown;
        if (dto?.Alliance is { } a && !string.IsNullOrWhiteSpace(a.Abbr))
        {
            alliance = new MeAlliance(a.Aid, ownKid ?? 0, a.Abbr.Trim(), a.Name);
            role = MeRoles.Parse(a.RankLabel, a.Rank, MeRoles.ParseRankMap(s.MeRankMap));
        }
        var me = MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = 0,
            Level = kind == "verified" ? VerificationLevel.Verified : VerificationLevel.Linked,
            VerificationMethod = kind == "verified" ? VerificationMethods.Owner : null,
            Governor = new MeGovernor(own, dto?.Uid, dto?.NickName, null, ownKid, dto?.Power, null, false, null),
            Kingdom = ownKid is { } k ? new MeKingdom(k, k, false, false) : null,
            Alliance = alliance,
            Role = role,
        };
        return new EligibilityPreviewResult(kind, own, other, await eligibility.EvaluateForAsync(request, me, ct), dto is not null);
    }
}
