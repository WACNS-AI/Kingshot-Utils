using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// Whether an anonymous visitor may open a feature. A card is public (link previews are fetched by crawlers and cached by
/// proxies), so it is never decided by who happens to ask: signed-in and owner visitors get no more than a crawler does.
/// </summary>
public interface IShareCardGate
{
    Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct);

    /// <summary>The feature's audience is <c>preview</c>: its card is the picture of the preview page, so it is served even behind the sign-in wall.</summary>
    Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct) => Task.FromResult(false);
}

public sealed class AnonymousShareCardGate(FeatureAccessStore store) : IShareCardGate
{
    public async Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct) =>
        await LevelAsync(featureKey, ct) is AudienceLevel.Everyone or AudienceLevel.Preview;

    public async Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct) =>
        await LevelAsync(featureKey, ct) is AudienceLevel.Preview;

    private async Task<AudienceLevel?> LevelAsync(string featureKey, CancellationToken ct) =>
        (await store.GetAllAsync(ct)).TryGetValue(featureKey, out var audience) && FeatureAudience.TryParse(audience, out var parsed)
            ? parsed.Level
            : null;
}
