namespace Kingshot_Utils.Admin;

/// <summary>One owner page: its nav id, its address and the resource key of its name.</summary>
public sealed record AdminSection(string Id, string Href, string LabelKey);

/// <summary>A group of owner pages shown together in the second nav row.</summary>
public sealed record AdminCategory(string Id, string LabelKey, IReadOnlyList<AdminSection> Sections);

/// <summary>
/// The owner area's two-level map: six categories, each holding the pages that belong together.
/// The first section of a category is where its category link goes.
/// </summary>
public static class AdminNavigation
{
    public static readonly IReadOnlyList<AdminCategory> Categories =
    [
        new("overview", "Admin.Cat.Overview", [
            new("overview", "/admin", "Admin.Tab.Overview"),
            new("status", "/admin/status", "Admin.Tab.Status"),
        ]),
        new("community", "Admin.Cat.Community", [
            new("events", "/admin/events", "Admin.Tab.Events"),
            new("eventtypes", "/admin/event-types", "Admin.Tab.EventTypes"),
            new("bearhunt", "/admin/bear-hunt", "Admin.Tab.BearHunt"),
        ]),
        new("giftcodes", "Admin.Cat.GiftCodes", [
            new("giftcodes", "/admin/gift-codes", "Admin.Tab.GiftCodes"),
            new("giftredeem", "/admin/gift-redeem", "Admin.Tab.GiftRedeem"),
        ]),
        new("members", "Admin.Cat.Members", [
            new("users", "/admin/users", "Admin.Tab.Users"),
            new("claims", "/admin/claims", "Admin.Tab.Claims"),
            new("plans", "/admin/plans", "Admin.Tab.Plans"),
            new("access", "/admin/access", "Admin.Tab.Access"),
            new("providers", "/admin/providers", "Admin.Tab.Providers"),
            new("removals", "/admin/removals", "Admin.Tab.Removals"),
        ]),
        new("datasources", "Admin.Cat.DataSources", [
            new("apiaccounts", "/admin/api-accounts", "Admin.Tab.ApiAccounts"),
            new("keys", "/admin/keys", "Admin.Tab.Keys"),
            new("usage", "/admin/usage", "Admin.Tab.Usage"),
            new("crawler", "/admin/crawler", "Admin.Tab.Crawler"),
            new("data", "/admin/data", "Admin.Tab.Data"),
            new("datareset", "/admin/data/reset", "Admin.Tab.DataReset"),
            new("history", "/admin/history", "Admin.Tab.History"),
        ]),
        new("site", "Admin.Cat.SiteSecurity", [
            new("settings", "/admin/settings", "Admin.Tab.Settings"),
            new("controls", "/admin/controls", "Admin.Tab.Controls"),
            new("password", "/admin/password", "Admin.Tab.Password"),
            new("traffic", "/admin/traffic", "Admin.Tab.Traffic"),
            new("blocking", "/admin/blocking", "Admin.Tab.Blocking"),
            new("audit", "/admin/audit", "Admin.Tab.Audit"),
            new("errors", "/admin/errors", "Admin.Tab.Errors"),
            new("logs", "/admin/logs", "Admin.Tab.Logs"),
            new("sitelog", "/admin/site-log", "Admin.Tab.SiteLog"),
        ]),
    ];

    /// <summary>The category holding the section, or the first category when the id is unknown.</summary>
    public static AdminCategory CategoryOf(string sectionId) =>
        Categories.FirstOrDefault(c => c.Sections.Any(s => s.Id == sectionId)) ?? Categories[0];

    /// <summary>The section with this id, or null.</summary>
    public static AdminSection? Find(string sectionId) => Categories.SelectMany(c => c.Sections).FirstOrDefault(s => s.Id == sectionId);
}
