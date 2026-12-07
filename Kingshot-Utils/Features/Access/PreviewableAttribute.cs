namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Marks an action (or controller) that can render a small stored-only preview for an anonymous visitor when the audience of
/// <see cref="FeatureKey"/> is <c>preview</c>. Three things read it: the site wall lets such a request through, <c>RequireFeatureFilter</c>
/// runs the action as a preview, and the <c>live-api</c> rate limit applies <c>preview.per_ip_per_minute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class PreviewableAttribute(string featureKey) : Attribute
{
    public string FeatureKey { get; } = featureKey;
}
