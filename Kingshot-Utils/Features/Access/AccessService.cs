using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Features.Access;

public abstract record FeatureGate
{
    public sealed record Allowed : FeatureGate;

    public sealed record NeedsSignIn : FeatureGate;

    public sealed record NeedsPlan(string PlanName) : FeatureGate;

    /// <summary>Owner-only for everyone else, or switched off.</summary>
    public sealed record Hidden : FeatureGate;
}

public interface IAccessService
{
    Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default);

    Task<bool> CanAsync(string featureKey, CancellationToken ct = default);
}

/// <summary>Decides whether the current visitor may use a feature, from the owner's per-feature audience setting.</summary>
public sealed class AccessService(FeatureAccessStore store, CurrentVisitor visitor, PlanService plans) : IAccessService
{
    public async Task<bool> CanAsync(string featureKey, CancellationToken ct = default) =>
        await GateAsync(featureKey, ct) is FeatureGate.Allowed;

    public async Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default)
    {
        var all = await store.GetAllAsync(ct);
        if (!all.TryGetValue(featureKey, out var audience))
        {
            throw new ArgumentException($"Unknown feature '{featureKey}'.", nameof(featureKey));
        }

        if (audience == Audiences.Off)
        {
            return new FeatureGate.Hidden();
        }

        if (visitor.IsOwner)
        {
            return new FeatureGate.Allowed();
        }

        switch (audience)
        {
            case Audiences.Everyone:
                return new FeatureGate.Allowed();
            case Audiences.SignedIn:
                return visitor.IsSignedIn ? new FeatureGate.Allowed() : new FeatureGate.NeedsSignIn();
            case Audiences.Owner:
                return new FeatureGate.Hidden();
        }

        if (Audiences.PlanKeyOf(audience) is not { } planKey)
        {
            return new FeatureGate.Hidden();
        }

        // A plan that no longer exists fails closed: owner only.
        var required = (await plans.ListAsync(ct)).FirstOrDefault(p => string.Equals(p.Key, planKey, StringComparison.Ordinal));
        if (required is null)
        {
            return new FeatureGate.Hidden();
        }

        // The default plan covers guests too, but a plan requirement always asks the visitor to sign in first.
        if (!visitor.IsSignedIn)
        {
            return new FeatureGate.NeedsSignIn();
        }

        var mine = await visitor.GetPlanAsync(ct);
        return mine.Rank >= required.Rank ? new FeatureGate.Allowed() : new FeatureGate.NeedsPlan(required.Name);
    }
}
