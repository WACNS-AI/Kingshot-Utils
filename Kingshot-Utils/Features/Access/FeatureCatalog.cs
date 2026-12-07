namespace Kingshot_Utils.Features.Access;

/// <summary>One gate-able feature and who may use it until the owner changes it. Name and description are resources <c>Feature.&lt;key&gt;.Name</c> / <c>.Description</c>.</summary>
public sealed record FeatureDefinition(string Key, string Audience);

public static class FeatureCatalog
{
    public static IReadOnlyList<FeatureDefinition> All { get; } =
    [
        new("player.location", "signed-in"),
        new("kingdom.browse-other", "everyone"),
        new("player.full-image", "everyone"),
        new("player.lookup", "everyone"),
        new("player.compare", "everyone"),
        new("player.heroes-gear", "everyone"),
        new("alliance.lookup", "everyone"),
        new("alliance.compare", "everyone"),
        new("kvk.matchups", "everyone"),
        new("data.refresh", "signed-in"),
        new("giftcodes.list", "everyone"),
        new("giftcodes.redeem", "everyone"),
        new("events.signups", "everyone"),
        new("events.calendar", "everyone"),
        new("history.view", "everyone"),
        new("history.watchlist", "everyone"),
        new("history.quiet", "owner"),
        new("bearhunt.view", "everyone"),
        new("insights.verdicts", "everyone"),
        new("insights.percentiles", "signed-in"),
        new("insights.projections", "everyone"),
        new("insights.anomalies", "signed-in"),
    ];

    public static FeatureDefinition? Find(string? key) => All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
}

/// <summary>Audience strings: <c>everyone</c>, <c>signed-in</c>, <c>plan:&lt;key&gt;</c>, <c>owner</c>, <c>off</c>.</summary>
public static class Audiences
{
    public const string Everyone = "everyone";
    public const string SignedIn = "signed-in";
    public const string Owner = "owner";
    public const string Off = "off";
    public const string PlanPrefix = "plan:";
    public const int MaxLength = 40;

    public static string Plan(string planKey) => PlanPrefix + planKey;

    /// <summary>The plan key of a <c>plan:&lt;key&gt;</c> audience, or null when the string is not of that form.</summary>
    public static string? PlanKeyOf(string audience) =>
        audience.StartsWith(PlanPrefix, StringComparison.Ordinal) && audience.Length > PlanPrefix.Length
            ? audience[PlanPrefix.Length..]
            : null;
}
