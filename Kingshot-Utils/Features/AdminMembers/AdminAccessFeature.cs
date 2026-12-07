using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>One row of the Feature access page. <see cref="Audience"/> is the stored text; <see cref="Parsed"/> is null when it cannot be read (the feature then behaves as owner only and the row shows red).</summary>
/// <param name="Effective">What a signed-out visitor, a signed-in user and a verified user would get, by the same evaluator the site uses (gate type names).</param>
public sealed record AdminAccessFeature(
    string Key,
    string Audience,
    string Group,
    bool Previewable,
    FeatureSensitivity Sensitivity,
    FeatureAudience? Parsed,
    IReadOnlyList<string> Effective
)
{
    /// <summary>Row for tests and callers that only know key and audience.</summary>
    public static AdminAccessFeature Of(string key, string audience) =>
        new(key, audience, FeatureGroups.Tools, false, FeatureSensitivity.None, FeatureAudience.TryParse(audience, out var a) ? a : null, []);
}
