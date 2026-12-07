using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// Whether an anonymous visitor may open a feature. A card is public (link previews are fetched by crawlers and cached by
/// proxies), so it is never decided by who happens to ask: signed-in and owner visitors get no more than a crawler does.
/// </summary>
public interface IShareCardGate
{
    Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct);
}

public sealed class AnonymousShareCardGate(FeatureAccessStore store) : IShareCardGate
{
    public async Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct) =>
        (await store.GetAllAsync(ct)).TryGetValue(featureKey, out var audience)
        && FeatureAudience.TryParse(audience, out var parsed)
        && parsed.Level == AudienceLevel.Everyone;
}
