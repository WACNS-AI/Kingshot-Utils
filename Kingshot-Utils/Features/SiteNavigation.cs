namespace Kingshot_Utils.Features;

/// <summary>One page in the menu: its nav section id, its address and the resource key of its label.</summary>
public sealed record NavLink(string Section, string Href, string LabelKey);

/// <summary>One of the five destinations: its id, address, label key, icon id and the pages behind it.</summary>
public sealed record NavTab(string Id, string Href, string LabelKey, string IconId, IReadOnlyList<NavLink> Links);

/// <summary>
/// The site's main menu: five destinations, each holding the pages that belong together.
/// A tab with no visible page is dropped; a tab without a fixed address points at its first visible page.
/// </summary>
public static class SiteNavigation
{
    private sealed record TabSpec(string Id, string? Href, string LabelKey, string IconId, IReadOnlyList<NavLink> Links);

    private static readonly TabSpec[] Specs =
    [
        new("home", "/", "Nav.Home", "home", [new("", "/", "Nav.Home")]),
        new(
            "scout",
            "/scout",
            "Nav.Scout",
            "scout",
            [
                new("players", "/players", "Nav.Players"),
                new("alliances", "/alliances", "Nav.Alliances"),
                new("kingdoms", "/kingdoms", "Nav.Kingdoms"),
            ]
        ),
        new("kvk", "/kvk", "Nav.Kvk", "kvk", [new("kvk", "/kvk", "Nav.Kvk")]),
        new(
            "events",
            "/events",
            "Nav.Events",
            "events",
            [
                new("events", "/events", "Nav.Events"),
                new("sign-ups", "/sign-ups", "Nav.Signups"),
                new("bear-hunt", "/bear-hunt", "Nav.BearHunt"),
            ]
        ),
        new(
            "more",
            null,
            "Nav.More",
            "more",
            [
                new("gift-codes", "/gift-codes", "Nav.GiftCodes"),
                new("watchlist", "/watchlist", "Nav.Watchlist"),
                new("history", "/history/quiet", "Nav.Quiet"),
                new("plans", "/plans", "Nav.Plans"),
                new("privacy", "/privacy", "Footer.Privacy"),
                new("account", "/account", "Auth.Nav.Account"),
            ]
        ),
    ];

    private static readonly NavLink AdminLink = new("admin", "/admin", "Auth.Nav.Admin");

    /// <summary>Section id to the tab that holds it. Anything not listed (including the empty home section) falls to home.</summary>
    private static readonly Dictionary<string, string> TabOfSection = new(StringComparer.Ordinal)
    {
        [""] = "home",
        ["scout"] = "scout",
        ["players"] = "scout",
        ["alliances"] = "scout",
        ["kingdoms"] = "scout",
        ["kvk"] = "kvk",
        ["events"] = "events",
        ["sign-ups"] = "events",
        ["bear-hunt"] = "events",
        ["gift-codes"] = "more",
        ["watchlist"] = "more",
        ["history"] = "more",
        ["plans"] = "more",
        ["privacy"] = "more",
        ["account"] = "more",
        ["admin"] = "more",
    };

    /// <summary>
    /// The tabs to show, in order. <paramref name="hiddenSections"/> are the sections the owner has switched off;
    /// the owner-only admin page is added to the last tab when <paramref name="isOwner"/> is set.
    /// </summary>
    public static IReadOnlyList<NavTab> Build(IReadOnlySet<string> hiddenSections, bool isOwner)
    {
        var tabs = new List<NavTab>();
        foreach (var spec in Specs)
        {
            var links = spec.Links.Where(l => !hiddenSections.Contains(l.Section)).ToList();
            if (spec.Id == "more" && isOwner)
            {
                links.Add(AdminLink);
            }

            if (links.Count == 0)
            {
                continue;
            }

            tabs.Add(new NavTab(spec.Id, spec.Href ?? links[0].Href, spec.LabelKey, spec.IconId, links));
        }

        return tabs;
    }

    /// <summary>True when the section belongs to a page in the menu (the empty home section included).</summary>
    public static bool IsKnownSection(string section) => TabOfSection.ContainsKey(section);

    /// <summary>The tab id for a request's first path segment (the section); unknown sections go to home.</summary>
    public static string TabFor(string section) => TabOfSection.TryGetValue(section, out var tab) ? tab : "home";
}
