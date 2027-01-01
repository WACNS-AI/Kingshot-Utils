namespace Kingshot_Utils.Features.Access;

/// <summary>How much a feature reveals about a player's private state. Drives the "sensitive" badge and the bulk action on the admin Feature access page.</summary>
public enum FeatureSensitivity
{
    None,
    Location,
    ShieldBurn,
}

/// <summary>The group tag on a feature (the admin Feature access page shows it, the menu may use it).</summary>
public static class FeatureGroups
{
    public const string Intel = "Intel";
    public const string KvK = "KvK";
    public const string Alliance = "Alliance";
    public const string Tools = "Tools";
    public const string Account = "Account";
    public const string Site = "Site";
}

/// <summary>
/// One gate-able feature and who may use it until the owner changes it (<see cref="Audience"/> is the grammar of
/// <see cref="FeatureAudience"/>). Name and description are resources <c>Feature.&lt;key&gt;.Name</c> / <c>.Description</c>.
/// <see cref="Previewable"/> keys may be set to the <c>preview</c> level.
/// </summary>
public sealed record FeatureDefinition(
    string Key,
    string Audience,
    string Group,
    bool Previewable = false,
    FeatureSensitivity Sensitivity = FeatureSensitivity.None
);

public static class FeatureCatalog
{
    public static IReadOnlyList<FeatureDefinition> All { get; } =
    [
        new("player.location", "signed-in", FeatureGroups.Intel, Sensitivity: FeatureSensitivity.Location),
        new("kingdom.browse-other", "everyone", FeatureGroups.Intel, Previewable: true),
        // Kingdom feeds: the transfers pages, and who may make a feed's page fetch what is not stored.
        new("kingdom.transfers", "everyone", FeatureGroups.Intel),
        new("kingdom.feed-load", "everyone", FeatureGroups.Intel),
        new("player.full-image", "everyone", FeatureGroups.Intel),
        new("player.lookup", "everyone", FeatureGroups.Intel, Previewable: true),
        new("player.compare", "everyone", FeatureGroups.Intel),
        new("player.heroes-gear", "everyone", FeatureGroups.Intel),
        new("player.troops", "signed-in", FeatureGroups.Intel),
        new("alliance.lookup", "everyone", FeatureGroups.Intel, Previewable: true),
        new("alliance.compare", "everyone", FeatureGroups.Intel),
        new("kvk.matchups", "everyone", FeatureGroups.KvK, Previewable: true),
        // S5-c: the opponent dossier (/kvk/{kid}/opponent); its shield column and who to hit also need kvk.shield-status.
        new("kvk.dossier", "signed-in", FeatureGroups.KvK),
        new("data.refresh", "signed-in", FeatureGroups.Tools),
        new("giftcodes.list", "everyone", FeatureGroups.Tools, Previewable: true),
        new("giftcodes.redeem", "everyone", FeatureGroups.Tools),
        new("events.signups", "everyone", FeatureGroups.Tools, Previewable: true),
        new("events.calendar", "everyone", FeatureGroups.Tools),
        // S7-a: the schedule page. Migration 0094 copies the audience of events.calendar into schedule.view when no row exists, so nothing opens by accident.
        new("schedule.view", "everyone", FeatureGroups.Tools),
        new("schedule.personal", "signed-in", FeatureGroups.Tools),
        new("history.view", "everyone", FeatureGroups.Intel),
        // S4-d: the change feed on the player page (and its Show more page).
        new("history.changes", "everyone", FeatureGroups.Intel),
        // S4-e: the roster CSV download of an alliance.
        new("alliance.roster-export", "signed-in", FeatureGroups.Intel),
        new("history.watchlist", "everyone", FeatureGroups.Intel),
        new("history.quiet", "owner", FeatureGroups.Intel),
        new("bearhunt.view", "everyone", FeatureGroups.Tools),
        new("share.chat", "everyone", FeatureGroups.Tools),
        new("insights.verdicts", "everyone", FeatureGroups.Intel),
        new("insights.percentiles", "signed-in", FeatureGroups.Intel),
        new("insights.projections", "everyone", FeatureGroups.Intel),
        new("insights.anomalies", "signed-in", FeatureGroups.Intel),
        // Stage 1 (N2): the "Was this useful?" prompt under verdict lines, and the footer Feedback link where members send a note.
        new("insights.feedback", "signed-in", FeatureGroups.Intel),
        new("feedback.send", "signed-in", FeatureGroups.Site),
        // Added by S1-3 (owner spec S1, section 6.3): the shield and burn keys (S4 and S5 use them) and the Advisor.
        new("player.shield-burn", "signed-in", FeatureGroups.Intel, Sensitivity: FeatureSensitivity.ShieldBurn),
        new("alliance.shield-burn", "signed-in", FeatureGroups.Intel, Sensitivity: FeatureSensitivity.ShieldBurn),
        new("kvk.shield-status", "signed-in", FeatureGroups.KvK, Sensitivity: FeatureSensitivity.ShieldBurn),
        new("advisor.use", "signed-in", FeatureGroups.Tools),
        new("intel.search", "everyone", FeatureGroups.Intel),
        // S4-h: My targets (/intel/targets). Not copied from history.watchlist: that key stays the owner's Featured list.
        new("intel.targets", "signed-in", FeatureGroups.Intel),
        new("search.live-lookup", "signed-in", FeatureGroups.Intel),
        new("changelog.view", "everyone", FeatureGroups.Site),
        new("notifications.manage", "signed-in", FeatureGroups.Account),
        // Added by S9-a: the personal Home ("My Command"). Hidden or not open to a visitor: that visitor gets the kingdom briefing.
        new("me.dashboard", "signed-in", FeatureGroups.Account),
        // S8-e: "What we hold about you" (/account/privacy). /privacy and the removal pages stay open to everyone, always.
        new("account.privacy", "signed-in", FeatureGroups.Account),
        new("notifications.push", "signed-in", FeatureGroups.Account),
    ];

    public static FeatureDefinition? Find(string? key) => All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
}

/// <summary>Audience strings: the levels <c>off</c>, <c>owner</c>, <c>officer</c>, <c>verified</c>, <c>signed-in</c>, <c>preview</c>, <c>everyone</c>, each optionally followed by <c>|plan:&lt;key&gt;</c>; a bare <c>plan:&lt;key&gt;</c> is the legacy owner-plus-plan form.</summary>
public static class Audiences
{
    public const string Everyone = "everyone";
    public const string SignedIn = "signed-in";
    public const string Owner = "owner";
    public const string Off = "off";
    public const string Officer = "officer";
    public const string Verified = "verified";
    public const string Preview = "preview";
    public const string PlanPrefix = "plan:";
    public const string PlanSeparator = "|";
    public const int MaxLength = 120;

    public static string Plan(string planKey) => PlanPrefix + planKey;

    /// <summary>The audience string for a level and an optional plan: <c>level|plan:key</c>, or the legacy <c>plan:key</c> for owner plus a plan.</summary>
    public static string Compose(AudienceLevel level, string? planKey) =>
        string.IsNullOrEmpty(planKey) ? NameOf(level)
        : level == AudienceLevel.Owner ? Plan(planKey)
        : NameOf(level) + PlanSeparator + Plan(planKey);

    public static string NameOf(AudienceLevel level) =>
        level switch
        {
            AudienceLevel.Off => Off,
            AudienceLevel.Owner => Owner,
            AudienceLevel.Officer => Officer,
            AudienceLevel.Verified => Verified,
            AudienceLevel.SignedIn => SignedIn,
            AudienceLevel.Preview => Preview,
            _ => Everyone,
        };

    public static bool TryLevel(string text, out AudienceLevel level)
    {
        switch (text)
        {
            case Off: level = AudienceLevel.Off; return true;
            case Owner: level = AudienceLevel.Owner; return true;
            case Officer: level = AudienceLevel.Officer; return true;
            case Verified: level = AudienceLevel.Verified; return true;
            case SignedIn: level = AudienceLevel.SignedIn; return true;
            case Preview: level = AudienceLevel.Preview; return true;
            case Everyone: level = AudienceLevel.Everyone; return true;
            default: level = AudienceLevel.Owner; return false;
        }
    }

    /// <summary>The plan key of a <c>plan:&lt;key&gt;</c> text, or null when the string is not of that form.</summary>
    public static string? PlanKeyOf(string audience) =>
        audience.StartsWith(PlanPrefix, StringComparison.Ordinal) && audience.Length > PlanPrefix.Length
            ? audience[PlanPrefix.Length..]
            : null;
}
