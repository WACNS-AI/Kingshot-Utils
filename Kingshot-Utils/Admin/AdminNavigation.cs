namespace Kingshot_Utils.Admin;

/// <summary>One owner page: its nav id, its address and the resource key of its name. <paramref name="Staff"/>: managers see it too.</summary>
public sealed record AdminSection(string Id, string Href, string LabelKey, bool Staff = false);

/// <summary>A group of owner pages shown together in the second nav row.</summary>
public sealed record AdminCategory(string Id, string LabelKey, IReadOnlyList<AdminSection> Sections);

/// <summary>
/// The owner area's two-level map: categories, each holding the pages that belong together.
/// The first section of a category is where its category link goes.
/// </summary>
public static class AdminNavigation
{
    public static readonly IReadOnlyList<AdminCategory> Categories =
    [
        new("overview", "Admin.Cat.Overview", [
            new("overview", "/admin", "Admin.Tab.Overview", true),
        ]),
        new("monitoring", "Admin.Cat.Monitoring", [
            new("status", "/admin/status", "Admin.Tab.Status", true),
            new("traffic", "/admin/traffic", "Admin.Tab.Traffic"),
            new("featureuse", "/admin/feature-use", "Admin.Tab.FeatureUse"),
            new("feedback", "/admin/feedback", "Admin.Tab.Feedback"),
            new("errors", "/admin/errors", "Admin.Tab.Errors"),
            new("logs", "/admin/logs", "Admin.Tab.Logs"),
            new("sitelog", "/admin/site-log", "Admin.Tab.SiteLog"),
            new("audit", "/admin/audit", "Admin.Tab.Audit"),
        ]),
        new("community", "Admin.Cat.Community", [
            new("events", "/admin/events", "Admin.Tab.Events", true),
            new("eventtypes", "/admin/event-types", "Admin.Tab.EventTypes", true),
            new("bearhunt", "/admin/bear-hunt", "Admin.Tab.BearHunt", true),
            new("allianceaccents", "/admin/alliances", "Admin.Tab.AllianceAccents", true),
            new("schedulemapping", "/admin/schedule-mapping", "Admin.Tab.ScheduleMapping"),
            new("targetsfeeds", "/admin/targets-feeds", "Admin.Tab.TargetsFeeds", true),
            new("changelog", "/admin/changelog", "Admin.Tab.Changelog", true),
        ]),
        new("giftcodes", "Admin.Cat.GiftCodes", [
            new("giftcodes", "/admin/gift-codes", "Admin.Tab.GiftCodes", true),
            new("giftredeem", "/admin/gift-redeem", "Admin.Tab.GiftRedeem", true),
        ]),
        new("members", "Admin.Cat.Members", [
            new("users", "/admin/users", "Admin.Tab.Users"),
            new("claims", "/admin/claims", "Admin.Tab.Claims"),
            new("access", "/admin/access", "Admin.Tab.Access"),
            new("ledger", "/admin/ledger", "Admin.Tab.Ledger"),
            new("plans", "/admin/plans", "Admin.Tab.Plans"),
            new("eligibility", "/admin/eligibility", "Admin.Tab.Eligibility"),
            new("providers", "/admin/providers", "Admin.Tab.Providers"),
            new("removals", "/admin/removals", "Admin.Tab.Removals"),
        ]),
        // Reserved categories: sibling PRs add their pages here (Game data: S2; Notifications: S6). A category with no page is not drawn.
        new("notifications", "Admin.Cat.Notifications", [
            new("notifications", "/admin/notifications", "Admin.Tab.Notifications", true),
            new("notifypush", "/admin/notifications/push", "Admin.Tab.NotifyPush", true),
            new("notifytypes", "/admin/notifications/types", "Admin.Tab.NotifyTypes", true),
            new("notifytemplates", "/admin/notifications/templates", "Admin.Tab.NotifyTemplates", true),
            new("notifylog", "/admin/notifications/log", "Admin.Tab.NotifyLog", true),
        ]),
        new("datasources", "Admin.Cat.DataSources", [
            new("apiaccounts", "/admin/api-accounts", "Admin.Tab.ApiAccounts"),
            new("keys", "/admin/keys", "Admin.Tab.Keys"),
            new("usage", "/admin/usage", "Admin.Tab.Usage", true),
            new("quota", "/admin/quota", "Admin.Tab.Quota", true),
            new("kingdomfeeds", "/admin/kingdom-feeds", "Admin.Tab.KingdomFeeds", true),
            new("crawler", "/admin/crawler", "Admin.Tab.Crawler", true),
            new("data", "/admin/data", "Admin.Tab.Data", true),
            new("datareset", "/admin/data/reset", "Admin.Tab.DataReset"),
            new("history", "/admin/history", "Admin.Tab.History", true),
        ]),
        new("gamedata", "Admin.Cat.GameData", [
            new("gamedata", "/admin/game-data", "Admin.Tab.GameData", true),
        ]),
        new("site", "Admin.Cat.SiteSecurity", [
            new("settings", "/admin/settings", "Admin.Tab.Settings", true),
            new("allsettings", "/admin/settings/all", "Admin.Tab.AllSettings", true),
            new("controls", "/admin/controls", "Admin.Tab.Controls", true),
            new("password", "/admin/password", "Admin.Tab.Password"),
            new("blocking", "/admin/blocking", "Admin.Tab.Blocking"),
            new("languages", "/admin/languages", "Admin.Tab.Languages"),
            new("style", "/admin/style", "Admin.Tab.Style", true),
        ]),
    ];

    /// <summary>Every page of every category in menu order, with its address, label key and owner-only flag (<c>!Staff</c>): what "Find a page" and any page index read.</summary>
    public static IEnumerable<AdminSection> AllSections => Categories.SelectMany(c => c.Sections);

    /// <summary>The categories as a manager sees them: only the staff pages, and no category left empty. Owner-only pages never appear.</summary>
    public static IReadOnlyList<AdminCategory> StaffCategories { get; } =
        Categories
            .Select(c => c with { Sections = c.Sections.Where(s => s.Staff).ToList() })
            .Where(c => c.Sections.Count > 0)
            .ToList();

    /// <summary>The category holding the section, or the first category when the id is unknown.</summary>
    public static AdminCategory CategoryOf(string sectionId) =>
        Categories.FirstOrDefault(c => c.Sections.Any(s => s.Id == sectionId)) ?? Categories[0];

    /// <summary>The section with this id, or null.</summary>
    public static AdminSection? Find(string sectionId) => Categories.SelectMany(c => c.Sections).FirstOrDefault(s => s.Id == sectionId);
}
