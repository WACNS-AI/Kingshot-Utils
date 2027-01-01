using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Changelog;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Search;

/// <summary>Who may see a page row: anyone, only a signed-in visitor, only a signed-out visitor, staff (owner or manager) or the owner.</summary>
public enum PageAudience
{
    Everyone,
    SignedIn,
    SignedOut,
    Staff,
    Owner,
}

/// <summary>
/// One user-facing page the spotlight can offer.
/// <paramref name="Key"/> names the search-words resource <c>Page.{Key}.Words</c> (a comma list, one per language).
/// <paramref name="Href"/> may hold <c>{kid}</c>, filled from the visitor's home kingdom (no home, no row; the row is then checked with <c>BrowseOtherGate</c> for that kingdom, not by a feature gate).
/// <paramref name="Gate"/> is the feature key whose gate must not be Hidden (null: no gate).
/// <paramref name="OrGate"/> is a second feature: a row that stands for two (Search: player or alliance lookup) shows while either gate is open.
/// <paramref name="MetaKey"/> is an optional resource key for the line under the label (admin rows say "Admin").
/// <paramref name="Switch"/> is a setting that must be on as well (a feed's switch).
/// <paramref name="ItemKey"/> is the menu item key of a row that comes from the menu: search hides it exactly when the menu does
/// (<see cref="ShellModelFactory.HiddenSectionsAsync"/>), so the two never disagree.
/// </summary>
public sealed record PageRow(
    string Key,
    string Href,
    string LabelKey,
    string? Gate = null,
    PageAudience Audience = PageAudience.Everyone,
    string? MetaKey = null,
    string? OrGate = null,
    string? ItemKey = null,
    SettingKey<bool>? Switch = null
);

/// <summary>
/// Every page a visitor can open, one row each, for the spotlight's "Pages" group. Built from the menu table
/// (<see cref="SiteNavigation"/>), the pages that sit in no menu, and the admin sections (<see cref="AdminNavigation"/>,
/// staff or owner only, the same split the admin menu uses). To add a page: add a row here and its
/// <c>Page.{Key}.Words</c> in both resx files; a test fails when a menu item or a words key is missing.
/// <see cref="Match"/> ranks rows for a query: label prefix, then word prefix in the label, then word prefix in the search words,
/// always against the English and the Arabic text, so an Arabic visitor typing "kvk" finds the KvK page.
/// </summary>
public static class PageCatalog
{
    /// <summary>
    /// The row key (<c>Page.{Key}.Words</c>) and the feature gate of each menu item, by item key. Search and Compare stand for two
    /// features (player and alliance), so <see cref="OrGates"/> names the second.
    /// </summary>
    private static readonly Dictionary<string, (string Key, string? Gate)> Items = new(StringComparer.Ordinal)
    {
        ["home.command"] = ("home", null),
        ["home.schedule"] = ("events", Kingshot_Utils.Features.Schedule.ScheduleFeatures.View),
        ["home.advisor"] = ("advisor", null),
        ["codes.list"] = ("gift-codes", GiftCodeFeatures.List),
        ["alliance.mine"] = ("my-alliance", "alliance.lookup"),
        ["alliance.activity"] = ("history", HistoryFeatures.Quiet),
        ["alliance.signups"] = ("sign-ups", EventFeatures.Signups),
        ["alliance.bear"] = ("bear-hunt", BearHuntFeatures.View),
        ["scout.search"] = ("scout-search", "player.lookup"),
        ["scout.kingdoms"] = ("kingdoms", null),
        ["scout.compare"] = ("compare", "player.compare"),
        ["scout.targets"] = ("watchlist", "intel.targets"),
        ["kvk.warroom"] = ("kvk", null),
        ["kvk.opponent"] = ("opponent", "kvk.dossier"),
        ["kvk.pairings"] = ("pairings", "kvk.matchups"),
        ["me.account"] = ("account", null),
        ["me.signups"] = ("my-signups", EventFeatures.Signups),
        ["me.notifications"] = ("notifications", NotifyFeatures.Manage),
        ["me.appearance"] = ("appearance", null),
        ["me.changelog"] = ("whats-new", ChangelogFeatures.View),
        ["me.privacy"] = ("privacy", null),
    };

    /// <summary>The second feature of a menu item that stands for two (shown while either gate is open).</summary>
    private static readonly Dictionary<string, string> OrGates = new(StringComparer.Ordinal)
    {
        ["scout.search"] = "alliance.lookup",
        ["scout.compare"] = "alliance.compare",
    };

    /// <summary>Pages in no menu.</summary>
    private static readonly PageRow[] Extras =
    [
        new("compare-players", "/players/compare", "Page.ComparePlayers", "player.compare"),
        new("compare-alliances", "/alliances/compare", "Page.CompareAlliances", "alliance.compare"),
        new("boards", "/kingdoms/{kid}/boards/personal_power", "Page.Boards"),
        new("plans", "/plans", "Nav.Plans"),
        new("transfers", "/transfers", "Transfers.Title", TransferService.Feature, Switch: TransferSettings.Enabled),
        new("signin", "/signin", "Auth.Nav.SignIn", null, PageAudience.SignedOut),
        new("verify", "/account/verify", "Verify.Title", null, PageAudience.SignedIn),
    ];

    /// <summary>True when the menu leaves this row's item out (<paramref name="hidden"/> is the menu's hidden-key set).</summary>
    public static bool HiddenByMenu(PageRow row, IReadOnlySet<string> hidden) => row.ItemKey is { } key && hidden.Contains(key);

    /// <summary>Every row, in menu order (the tabs, then the Me menu), then the extras, then the admin sections.</summary>
    public static IReadOnlyList<PageRow> Rows { get; } = BuildRows();

    private static List<PageRow> BuildRows()
    {
        var rows = new List<PageRow>();
        foreach (var tab in SiteNavigation.All)
        foreach (var link in tab.Links)
        {
            var (key, gate) = Items[link.Key];
            rows.Add(new PageRow(key, link.Href, link.LabelKey, gate, link.SignedInOnly ? PageAudience.SignedIn : PageAudience.Everyone, null, OrGates.GetValueOrDefault(link.Key), link.Key));
        }

        // The Me menu (the owner's Admin row is the admin sections below).
        foreach (var me in SiteNavigation.MeMenu(signedIn: true, isOwner: false).Concat(SiteNavigation.MeMenu(signedIn: false, isOwner: false)).DistinctBy(m => m.Key))
        {
            var (key, gate) = Items[me.Key];
            rows.Add(new PageRow(key, me.Href, me.LabelKey, gate, me.Show == MeAudience.SignedIn ? PageAudience.SignedIn : PageAudience.Everyone));
        }

        rows.AddRange(Extras);
        foreach (var section in AdminNavigation.Categories.SelectMany(c => c.Sections))
            rows.Add(new PageRow("admin-" + section.Id, section.Href, section.LabelKey, null, section.Staff ? PageAudience.Staff : PageAudience.Owner, "Auth.Nav.Admin"));
        return rows;
    }

    /// <summary>The search words of a row in one language ("en" or "ar"): the comma list of <c>Page.{Key}.Words</c>, lower-cased.</summary>
    public static IReadOnlyList<string> WordsOf(PageRow row, Func<string, string, string?> text, string lang) =>
        (text("Page." + row.Key + ".Words", lang) ?? "")
            .Split([',', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.ToLowerInvariant())
            .ToList();

    /// <summary>
    /// The rows that match <paramref name="query"/>, best first (ties keep catalog order), at most <paramref name="take"/>.
    /// <paramref name="text"/> returns a resource's text in a language, or null when it has none.
    /// </summary>
    public static IReadOnlyList<PageRow> Match(string query, IEnumerable<PageRow> rows, Func<string, string, string?> text, int take)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0 || take <= 0)
            return [];
        var ranked = new List<(int Rank, int Order, PageRow Row)>();
        var order = 0;
        foreach (var row in rows)
        {
            var best = int.MaxValue;
            foreach (var lang in Languages)
            {
                var label = (text(row.LabelKey, lang) ?? "").ToLowerInvariant();
                if (label.StartsWith(q, StringComparison.Ordinal))
                    best = Math.Min(best, 0);
                else if (WordStartsWith(label, q))
                    best = Math.Min(best, 1);
                else if (WordsOf(row, text, lang).Any(w => w.StartsWith(q, StringComparison.Ordinal) || WordStartsWith(w, q)))
                    best = Math.Min(best, 2);
            }

            if (best != int.MaxValue)
                ranked.Add((best, order, row));
            order++;
        }

        return ranked.OrderBy(r => r.Rank).ThenBy(r => r.Order).Select(r => r.Row).Take(take).ToList();
    }

    /// <summary>True when a visitor with these facts may see a row of this audience. The owner counts as staff.</summary>
    public static bool AudienceAllows(PageAudience audience, bool signedIn, bool staff, bool owner) =>
        audience switch
        {
            PageAudience.SignedIn => signedIn,
            PageAudience.SignedOut => !signedIn,
            PageAudience.Staff => staff || owner,
            PageAudience.Owner => owner,
            _ => true,
        };

    /// <summary>The languages every row is matched in.</summary>
    public static readonly string[] Languages = ["en", "ar"];

    private static bool WordStartsWith(string s, string q)
    {
        var i = 0;
        while (i < s.Length)
        {
            if (string.CompareOrdinal(s, i, q, 0, q.Length) == 0)
                return true;
            var next = s.IndexOfAny([' ', '-', '/', '(', '.'], i);
            if (next < 0)
                return false;
            i = next + 1;
        }

        return false;
    }

    /// <summary>A resource's text in one language, read with that language as the UI culture for the call. Null when the key is missing.</summary>
    public static string? TextIn(IStringLocalizer localizer, string key, string lang)
    {
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
            var s = localizer[key];
            return s.ResourceNotFound ? null : s.Value;
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }
    }
}
