namespace Kingshot_Utils.Admin;

/// <summary>One owner page: its nav id, its address and the resource key of its name.</summary>
public sealed record AdminSection(string Id, string Href, string LabelKey);

/// <summary>A group of owner pages shown together in the second nav row.</summary>
public sealed record AdminCategory(string Id, string LabelKey, IReadOnlyList<AdminSection> Sections);

/// <summary>
/// The owner area's two-level map: five categories, each holding the pages that belong together.
/// The first section of a category is where its category link goes.
/// </summary>
public static class AdminNavigation
{
    public static readonly IReadOnlyList<AdminCategory> Categories =
    [
        new(
            "site",
            "Admin.Cat.Site",
            [
                new("settings", "/admin?tab=settings", "Admin.Tab.Settings"),
                new("controls", "/admin?tab=controls", "Admin.Tab.Controls"),
                new("status", "/admin?tab=status", "Admin.Tab.Status"),
                new("password", "/admin?tab=password", "Admin.Tab.Password"),
            ]
        ),
        new(
            "data",
            "Admin.Cat.Data",
            [
                new("apiaccounts", "/admin/api-accounts", "Admin.Tab.ApiAccounts"),
                new("keys", "/admin/keys", "Admin.Tab.Keys"),
                new("usage", "/admin/usage", "Admin.Tab.Usage"),
                new("sitelog", "/admin/site-log", "Admin.Tab.SiteLog"),
                new("crawler", "/admin/crawler", "Admin.Tab.Crawler"),
                new("data", "/admin/data", "Admin.Tab.Data"),
                new("history", "/admin/history", "Admin.Tab.History"),
            ]
        ),
        new(
            "people",
            "Admin.Cat.People",
            [
                new("users", "/admin/users", "Admin.Tab.Users"),
                new("plans", "/admin/plans", "Admin.Tab.Plans"),
                new("access", "/admin/access", "Admin.Tab.Access"),
                new("providers", "/admin/providers", "Admin.Tab.Providers"),
                new("claims", "/admin/claims", "Admin.Tab.Claims"),
            ]
        ),
        new(
            "tools",
            "Admin.Cat.Tools",
            [
                new("events", "/admin/events", "Admin.Tab.Events"),
                new("giftcodes", "/admin/gift-codes", "Admin.Tab.GiftCodes"),
                new("giftredeem", "/admin/gift-redeem", "Admin.Tab.GiftRedeem"),
                new("bearhunt", "/admin/bear-hunt", "Admin.Tab.BearHunt"),
            ]
        ),
        new(
            "safety",
            "Admin.Cat.Safety",
            [
                new("traffic", "/admin/traffic", "Admin.Tab.Traffic"),
                new("blocking", "/admin/blocking", "Admin.Tab.Blocking"),
                new("removals", "/admin/removals", "Admin.Tab.Removals"),
                new("audit", "/admin/audit", "Admin.Tab.Audit"),
                new("errors", "/admin/errors", "Admin.Tab.Errors"),
                new("logs", "/admin/logs", "Admin.Tab.Logs"),
            ]
        ),
    ];

    /// <summary>The category holding the section, or the first category when the id is unknown.</summary>
    public static AdminCategory CategoryOf(string sectionId) =>
        Categories.FirstOrDefault(c => c.Sections.Any(s => s.Id == sectionId)) ?? Categories[0];

    /// <summary>The section with this id, or null.</summary>
    public static AdminSection? Find(string sectionId) => Categories.SelectMany(c => c.Sections).FirstOrDefault(s => s.Id == sectionId);
}
