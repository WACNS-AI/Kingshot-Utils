using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Notifications;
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
/// <paramref name="MetaKey"/> is an optional resource key for the line under the label (admin rows say "Admin").
/// </summary>
public sealed record PageRow(
    string Key,
    string Href,
    string LabelKey,
    string? Gate = null,
    PageAudience Audience = PageAudience.Everyone,
    string? MetaKey = null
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
    /// <summary>The nav sections that the owner can switch off, and the feature gate each one follows.</summary>
    private static readonly Dictionary<string, string> NavGates = new(StringComparer.Ordinal)
    {
        ["players"] = "player.lookup",
        ["alliances"] = "alliance.lookup",
        ["gift-codes"] = GiftCodeFeatures.List,
        ["sign-ups"] = EventFeatures.Signups,
        ["bear-hunt"] = BearHuntFeatures.View,
        ["watchlist"] = HistoryFeatures.Watchlist,
        ["history"] = HistoryFeatures.Quiet,
    };

    /// <summary>Pages in no menu.</summary>
    private static readonly PageRow[] Extras =
    [
        new("advisor", "/advisor", "Page.Advisor"),
        new("notifications", "/notifications", "Notify.Page.Title", NotifyFeatures.Manage, PageAudience.SignedIn),
        new("pairings", "/kvk/matchups", "Page.Pairings", "kvk.matchups"),
        new("compare-players", "/players/compare", "Page.ComparePlayers", "player.compare"),
        new("compare-alliances", "/alliances/compare", "Page.CompareAlliances", "alliance.compare"),
        new("boards", "/kingdoms/{kid}/boards/personal_power", "Page.Boards"),
        new("signin", "/signin", "Auth.Nav.SignIn", null, PageAudience.SignedOut),
    ];

    /// <summary>Every row, in menu order, then the extras, then the admin sections.</summary>
    public static IReadOnlyList<PageRow> Rows { get; } = BuildRows();

    private static List<PageRow> BuildRows()
    {
        var rows = new List<PageRow>();
        foreach (var tab in SiteNavigation.Build(new HashSet<string>(StringComparer.Ordinal), false))
        foreach (var link in tab.Links)
        {
            var key = link.Section.Length == 0 ? "home" : link.Section;
            NavGates.TryGetValue(link.Section, out var gate);
            rows.Add(new PageRow(key, link.Href, link.LabelKey, gate, link.Section == "account" ? PageAudience.SignedIn : PageAudience.Everyone));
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
