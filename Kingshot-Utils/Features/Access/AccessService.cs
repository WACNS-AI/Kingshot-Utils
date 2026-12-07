using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Access;

public abstract record FeatureGate
{
    /// <summary>For a gate that failed on its level while the audience also names a plan: the plan's name, so the notice can add "Or get the {0} plan." Null otherwise.</summary>
    public string? AlsoPlanName { get; init; }

    public sealed record Allowed : FeatureGate;

    /// <summary>An anonymous visitor on a <c>preview</c> audience: the action may render its small preview, and nothing else may run.</summary>
    public sealed record Preview : FeatureGate;

    public sealed record NeedsSignIn : FeatureGate;

    public sealed record NeedsLink : FeatureGate;

    public sealed record NeedsVerification : FeatureGate;

    /// <param name="MinRank">The lowest alliance role (1 to 5) that may use it.</param>
    /// <param name="WeakMethod">Verified, but only by a method that does not count for officer features (a screenshot).</param>
    /// <param name="RoleUnknown">Verified by a strong method, but the stored copy gives no role to check.</param>
    public sealed record NeedsRole(int MinRank, bool WeakMethod = false, bool RoleUnknown = false) : FeatureGate;

    public sealed record NeedsPlan(string PlanName) : FeatureGate;

    /// <summary>Owner-only for everyone else, or switched off.</summary>
    public sealed record Hidden : FeatureGate;

    /// <summary>The gate to show as a notice: a <see cref="Preview"/> that no action can render is the sign-in notice.</summary>
    public FeatureGate AsNotice() => this is Preview ? new NeedsSignIn() : this;
}

public interface IAccessService
{
    Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default);

    /// <summary>True only for <see cref="FeatureGate.Allowed"/>; a <see cref="FeatureGate.Preview"/> counts as no.</summary>
    Task<bool> CanAsync(string featureKey, CancellationToken ct = default);

    /// <summary>The gate for a given Me context, for jobs and tests (no request needed).</summary>
    Task<FeatureGate> GateForAsync(string featureKey, MeContext me, CancellationToken ct = default) =>
        throw new NotSupportedException("This IAccessService has no Me-based gate.");

    /// <summary>The gate is <see cref="FeatureGate.Preview"/>. (Default bodies are built on <see cref="GateAsync"/>, so test doubles that only answer that keep working.)</summary>
    async Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Preview;

    /// <summary><see cref="FeatureGate.Allowed"/> or <see cref="FeatureGate.Preview"/>: links, menu entries and search boxes that lead to a page a visitor can open.</summary>
    async Task<bool> CanOpenAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Allowed or FeatureGate.Preview;
}

/// <summary>Decides whether the current visitor may use a feature, from the owner's per-feature audience setting (the grammar of <see cref="FeatureAudience"/>).</summary>
public sealed class AccessService(
    FeatureAccessStore store,
    CurrentVisitor visitor,
    PlanService plans,
    IMeAccessor me,
    SettingsSnapshot settings,
    ILogger<AccessService>? log = null
) : IAccessService
{
    public async Task<bool> CanAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Allowed;

    public async Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Preview;

    public async Task<bool> CanOpenAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Allowed or FeatureGate.Preview;

    public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) => DecideAsync(featureKey, null, ct);

    public Task<FeatureGate> GateForAsync(string featureKey, MeContext context, CancellationToken ct = default) =>
        DecideAsync(featureKey, context ?? throw new ArgumentNullException(nameof(context)), ct);

    private async Task<FeatureGate> DecideAsync(string featureKey, MeContext? given, CancellationToken ct)
    {
        var all = await store.GetAllAsync(ct);
        if (!all.TryGetValue(featureKey, out var text))
        {
            throw new ArgumentException($"Unknown feature '{featureKey}'.", nameof(featureKey));
        }

        if (!FeatureAudience.TryParse(text, out var audience))
        {
            log?.LogWarning("Feature {Feature} has an audience that cannot be read ({Audience}); treating it as owner only", featureKey, text);
            audience = FeatureAudience.OwnerOnly;
        }

        if (audience.Level == AudienceLevel.Off)
        {
            return new FeatureGate.Hidden();
        }

        var isOwner = given is null ? visitor.IsOwner : given.Visitor == MeVisitor.Owner;
        if (isOwner)
        {
            return new FeatureGate.Allowed();
        }

        var signedIn = given is null ? visitor.IsSignedIn : given.IsSignedIn;
        var userId = given is null ? visitor.UserId : given.UserId;

        // Only the verified and officer levels need the Me context; it is memoized per request and cached per user.
        var context = given;
        if (context is null && signedIn && audience.Level is AudienceLevel.Verified or AudienceLevel.Officer)
        {
            context = await me.GetAsync(ct);
        }

        Plan? required = null;
        var planRank = 0;
        if (audience.PlanKey is { } planKey)
        {
            required = (await plans.ListAsync(ct)).FirstOrDefault(p => string.Equals(p.Key, planKey, StringComparison.Ordinal));
            if (required is null)
            {
                // A plan that no longer exists fails closed: the suffix is ignored (a legacy plan audience becomes owner only).
                log?.LogWarning("Feature {Feature} names plan {Plan}, which no longer exists; ignoring it", featureKey, planKey);
            }
            else if (signedIn)
            {
                planRank = (await plans.EffectiveFor(userId, ct)).Rank;
            }
        }

        var minRank = Math.Clamp(settings.Current.MeOfficerMinRank, SiteSettings.MinMeOfficerRank, SiteSettings.MaxMeOfficerRank);
        var subject = new AudienceSubject(
            false,
            signedIn,
            context?.Level ?? VerificationLevel.None,
            context is not null && me.IsStrong(context),
            context is not null && me.IsOfficer(context),
            context is not null && context.Role != AllianceRole.Unknown,
            minRank,
            planRank
        );
        return AudienceEvaluator.Evaluate(audience, subject, required);
    }
}
