namespace Kingshot_Utils.Features;

/// <summary>
/// One page in the menu: its stable key (<c>home.schedule</c>), its address and the resource key of its label. The key is also what
/// the owner's feature gates hide (see <c>ShellModelFactory.HiddenSectionsAsync</c>). <see cref="SignedInOnly"/> pages are drawn for
/// signed-in visitors only (the page itself needs a sign-in).
/// </summary>
public sealed record NavLink(string Key, string Href, string LabelKey, bool SignedInOnly = false);

/// <summary>
/// One of the five destinations: its id, address, label key, icon id and the pages behind it. <see cref="KeepLatin"/> labels (KvK)
/// stay Latin in every language and are drawn left to right.
/// </summary>
public sealed record NavTab(string Id, string Href, string LabelKey, string IconId, IReadOnlyList<NavLink> Links, bool KeepLatin = false);

/// <summary>What the menu says is active for a request: the tab id and the item key inside it (null for the Me menu's own pages).</summary>
public sealed record NavActive(string TabId, string ItemKey);

/// <summary>One row of the Me menu: a page that is not a tab (account, appearance, privacy, admin). <see cref="Show"/> says who sees it.</summary>
public sealed record MeLink(string Key, string Href, string LabelKey, MeAudience Show);

/// <summary>Who a Me menu row is drawn for.</summary>
public enum MeAudience
{
    Everyone,
    SignedIn,
    Owner,
}

/// <summary>
/// The site's main menu, grouped by job: Today, Codes, Alliance, Scout, KvK. A tab with no visible page is dropped; a tab's address is its
/// first visible page (a tab with one visible page is a plain link). Account, appearance and the owner's admin page are not tabs: they
/// are the Me menu (<see cref="MeMenu"/>). Which tab a page marks is <see cref="Resolve"/>.
/// </summary>
public static class SiteNavigation
{
    public const string TodayTab = "home";
    public const string CodesTab = "codes";
    public const string AllianceTab = "alliance";
    public const string ScoutTab = "scout";
    public const string KvkTab = "kvk";

    private static readonly NavTab[] Specs =
    [
        new(
            TodayTab,
            "/",
            "Nav.Tab.Today",
            "home",
            [
                new("home.command", "/", "Nav.MyCommand"),
                new("home.schedule", "/schedule", "Nav.Schedule"),
                new("home.advisor", "/advisor", "Nav.Advisor", SignedInOnly: true),
            ]
        ),
        new(CodesTab, "/gift-codes", "Nav.Tab.Codes", "gift", [new("codes.list", "/gift-codes", "Nav.GiftCodes")]),
        new(
            AllianceTab,
            "/alliance",
            "Nav.Tab.Alliance",
            "alliance",
            [
                new("alliance.mine", "/alliance", "Nav.MyAlliance"),
                new("alliance.activity", "/history/quiet", "Nav.MemberActivity"),
                new("alliance.signups", "/sign-ups", "Nav.Signups"),
                new("alliance.bear", "/bear-hunt", "Nav.BearHunt"),
            ]
        ),
        new(
            ScoutTab,
            "/intel",
            "Nav.Scout",
            "scout",
            [
                new("scout.search", "/intel", "Nav.Search"),
                new("scout.kingdoms", "/kingdoms", "Nav.Kingdoms"),
                new("scout.compare", "/intel/compare", "Nav.Compare"),
                new("scout.targets", "/intel/targets", "Nav.Targets"),
            ]
        ),
        new(
            KvkTab,
            "/kvk",
            "Nav.Tab.Kvk",
            "kvk",
            [
                new("kvk.warroom", "/kvk", "Nav.WarRoom"),
                // The visitor's own dossier: /kvk/opponent sends on to /kvk/{kid}/opponent for their kingdom (S5-c).
                new("kvk.opponent", "/kvk/opponent", "Nav.Kvk.Opponent"),
                new("kvk.pairings", "/kvk/matchups", "Nav.Pairings"),
            ],
            KeepLatin: true
        ),
    ];

    /// <summary>The Me menu, in order. Rows whose page does not exist yet (Help localize) are added with their pages.</summary>
    private static readonly MeLink[] MeSpecs =
    [
        new("me.account", "/account", "Auth.Nav.Account", MeAudience.SignedIn),
        new("me.signups", "/sign-ups/mine", "Signups.Mine.Title", MeAudience.SignedIn),
        new("me.notifications", "/notifications", "Notify.Page.Title", MeAudience.SignedIn),
        new("me.appearance", "/appearance", "Nav.Appearance", MeAudience.Everyone),
        new("me.changelog", "/changelog", "Nav.WhatsNew", MeAudience.Everyone),
        new("me.privacy", "/privacy", "Footer.Privacy", MeAudience.Everyone),
        new("me.admin", "/admin", "Auth.Nav.Admin", MeAudience.Owner),
    ];

    /// <summary>Every item key, so a failed access lookup can hide all the gated ones.</summary>
    public static IEnumerable<string> ItemKeys => Specs.SelectMany(t => t.Links).Select(l => l.Key);

    /// <summary>
    /// The tabs to show, in order. <paramref name="hiddenKeys"/> are the item keys the owner has switched off (their feature is Hidden).
    /// A signed-in-only page is drawn only when <paramref name="signedIn"/>. <paramref name="isOwner"/> is kept for callers that pass it;
    /// the owner's admin page is a Me menu row, not a tab item.
    /// </summary>
    public static IReadOnlyList<NavTab> Build(IReadOnlySet<string> hiddenKeys, bool isOwner = false, bool signedIn = true)
    {
        var tabs = new List<NavTab>();
        foreach (var spec in Specs)
        {
            var links = spec.Links.Where(l => !hiddenKeys.Contains(l.Key) && (signedIn || !l.SignedInOnly)).ToList();
            if (links.Count == 0)
                continue;
            tabs.Add(spec with { Href = links[0].Href, Links = links });
        }

        return tabs;
    }

    /// <summary>The Me menu rows this visitor sees, in order.</summary>
    public static IReadOnlyList<MeLink> MeMenu(bool signedIn, bool isOwner) =>
        MeSpecs
            .Where(m =>
                m.Show switch
                {
                    MeAudience.SignedIn => signedIn,
                    MeAudience.Owner => isOwner,
                    _ => true,
                }
            )
            .ToList();

    /// <summary>
    /// Path prefixes and the item each marks, longest match wins. Pages in no tab (sign-in, account, appearance, privacy, plans, admin, errors,
    /// share cards) are not here: they mark nothing. A prefix matches whole path segments (<c>/events</c> matches <c>/events/240</c>, not <c>/eventsx</c>).
    /// </summary>
    private static readonly (string Prefix, string Tab, string Item)[] Routes =
    [
        ("/events", TodayTab, "home.schedule"),
        ("/schedule", TodayTab, "home.schedule"),
        ("/advisor", TodayTab, "home.advisor"),
        ("/gift-codes", CodesTab, "codes.list"),
        ("/transfers", ScoutTab, "scout.kingdoms"),
        ("/claims", CodesTab, "codes.list"),
        ("/alliance", AllianceTab, "alliance.mine"),
        ("/alliance/officers", AllianceTab, "alliance.officers"),
        ("/history/quiet", AllianceTab, "alliance.activity"),
        ("/sign-ups", AllianceTab, "alliance.signups"),
        ("/bear-hunt", AllianceTab, "alliance.bear"),
        ("/intel", ScoutTab, "scout.search"),
        ("/intel/compare", ScoutTab, "scout.compare"),
        ("/intel/targets", ScoutTab, "scout.targets"),
        ("/scout", ScoutTab, "scout.search"),
        ("/search", ScoutTab, "scout.search"),
        ("/players", ScoutTab, "scout.search"),
        ("/players/compare", ScoutTab, "scout.compare"),
        ("/alliances", ScoutTab, "scout.search"),
        ("/alliances/compare", ScoutTab, "scout.compare"),
        ("/kingdoms", ScoutTab, "scout.kingdoms"),
        ("/watchlist", ScoutTab, "scout.targets"),
        ("/kvk", KvkTab, "kvk.warroom"),
        ("/kvk/matchups", KvkTab, "kvk.pairings"),
        ("/kvk/opponent", KvkTab, "kvk.opponent"),
    ];

    /// <summary>
    /// Whether <paramref name="alliance"/> is the visitor's own for the person-aware Alliance tab. Only an alliance the player chose
    /// (Personal) or their claimed governor's (Linked) counts; a remembered or site alliance never does, so the tab does not flip on reload.
    /// </summary>
    public static bool IsMyAlliance(Entry.EntryAlliance? alliance, int kid, string tag) =>
        alliance is { Source: Entry.EntrySource.Personal or Entry.EntrySource.Linked } a
        && a.Kid == kid
        && string.Equals(a.Tag, tag, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Which tab and item a GET path marks, or null for a page in no tab. The home page marks Today. <paramref name="isMyAlliance"/> is the
    /// person-aware rule: an alliance page (<c>/alliances/{kid}/{tag}</c>) that is the visitor's own marks Alliance, any other marks Scout.
    /// A KvK page for a kingdom (<c>/kvk/{kid}/opponent</c>, <c>/kvk/{kid}/prep</c>) marks KvK and its own item when the menu has one.
    /// </summary>
    public static NavActive? Resolve(string? path, Func<int, string, bool>? isMyAlliance = null, bool pickingAlliance = false)
    {
        var p = "/" + (path ?? "").Trim('/').ToLowerInvariant();
        if (p == "/")
            return new NavActive(TodayTab, "home.command");

        var segments = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // /alliances/{kid}/{tag}: mine (Alliance) or anyone's (Scout).
        if (segments is ["alliances", var kid, _, ..] && int.TryParse(kid, out var kidNumber) && kidNumber > 0)
        {
            return isMyAlliance is not null && isMyAlliance(kidNumber, segments[2])
                ? new NavActive(AllianceTab, "alliance.mine")
                : new NavActive(ScoutTab, "scout.search");
        }

        // The pick panel of /alliance (an unresolved Alliance tab) lives on the Scout page but belongs to the Alliance tab.
        if (pickingAlliance && segments is ["intel"] or ["scout"])
            return new NavActive(AllianceTab, "alliance.mine");

        // /kvk/{kid}/opponent and /kvk/{kid}/prep: items that are added with their pages.
        if (segments is ["kvk", var k, ..] && int.TryParse(k, out _))
        {
            return segments.Length >= 3 && segments[2] is "opponent" or "prep"
                ? new NavActive(KvkTab, "kvk." + segments[2])
                : new NavActive(KvkTab, "kvk.warroom");
        }

        (string Prefix, string Tab, string Item)? best = null;
        foreach (var route in Routes)
        {
            var matches = p == route.Prefix || p.StartsWith(route.Prefix + "/", StringComparison.Ordinal);
            if (matches && (best is null || route.Prefix.Length > best.Value.Prefix.Length))
                best = route;
        }

        return best is { } hit ? new NavActive(hit.Tab, hit.Item) : null;
    }

    /// <summary>The tabs' own address list for every tab, ignoring gates: used by tests that walk the whole tree.</summary>
    public static IReadOnlyList<NavTab> All => Specs;
}
