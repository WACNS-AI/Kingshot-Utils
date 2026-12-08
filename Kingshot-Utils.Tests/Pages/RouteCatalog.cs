using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Pages;

/// <summary>What a GET route answers with, so a test knows which checks fit it.</summary>
public enum PageKind
{
    /// <summary>A full page in the site layout.</summary>
    Html,

    /// <summary>A fragment (no layout) that a script loads into a page.</summary>
    Partial,
    Json,

    /// <summary>A download or an image.</summary>
    File,

    /// <summary>A complete HTML page with no site layout, saved for offline use (it shows both languages and carries no scripts).</summary>
    Standalone,

    /// <summary>A 3xx to a local address.</summary>
    Redirect,
}

/// <summary>Who may open a route: <see cref="Anyone"/> (a guest), a signed-in <see cref="User"/>, or the <see cref="Owner"/>.</summary>
public enum PageAccess
{
    Anyone,
    User,
    Owner,
}

/// <param name="Template">
/// The route's pattern as ASP.NET holds it (<c>RoutePattern.RawText</c>). The conventional Home routes are keyed
/// <c>Home/Index</c> and <c>Home/Error</c>: the one pattern <c>{controller=Home}/{action=Index}/{id?}</c> serves both.
/// </param>
public sealed record RouteSample(string Template, PageKind Kind, PageAccess Access);

/// <summary>
/// Every GET route of the site, with what it answers and who may open it. One test compares this list with the routes the
/// site really has, so a new page cannot be added without being listed here, and so checked.
/// Where an action either redirects or renders depending on its query, the sample address is the one the seeded site
/// makes deterministic, and the kind says which (see the comment on each).
/// </summary>
public static class RouteCatalog
{
    public static IReadOnlyList<RouteSample> All { get; } =
    [
        // ---- public ----
        new("Home/Index", PageKind.Html, PageAccess.Anyone),
        new("Home/Error", PageKind.Html, PageAccess.Anyone),
        new("account", PageKind.Html, PageAccess.User),
        new("notifications", PageKind.Html, PageAccess.User),
        new("notifications/settings", PageKind.Html, PageAccess.User),
        // Seeded: claims on, another account holds the id, so the form renders (otherwise it redirects to /account).
        new("account/claim", PageKind.Html, PageAccess.User),
        // A guest sees the "sign in to verify" card (200), so this is open to anyone; the actions behind it need an account.
        new("account/verify", PageKind.Html, PageAccess.Anyone),
        // The sample is a well-formed token that matches no link: the page answers with the "link not valid" page (404).
        new("account/set-password/{token}", PageKind.Html, PageAccess.Anyone),
        new("advisor", PageKind.Html, PageAccess.User),
        new("appearance", PageKind.Html, PageAccess.Anyone),
        // The seeded site has a home alliance, so /alliance goes to its page (without one it goes to the pick panel on /intel).
        new("alliance", PageKind.Redirect, PageAccess.Anyone),
        // S3-b: a legacy address, answered by LegacyRedirectMiddleware with a redirect to the page that replaced it.
        new("alliances", PageKind.Redirect, PageAccess.Anyone),
        new("alliances/{kid:int}/{tag}", PageKind.Html, PageAccess.Anyone),
        new("alliances/compare", PageKind.Html, PageAccess.Anyone),
        // A valid kingdom id and tag redirect to the alliance page; an invalid one would render the form again.
        new("alliances/lookup", PageKind.Redirect, PageAccess.Anyone),
        // S3-c: the search moved to /intel; LegacyRedirectMiddleware answers the old address.
        new("alliances/search", PageKind.Redirect, PageAccess.Anyone),
        // S3-c: the search moved to /intel; LegacyRedirectMiddleware answers the old address.
        new("alliances/suggest", PageKind.Redirect, PageAccess.Anyone),
        new("bear-hunt", PageKind.Html, PageAccess.Anyone),
        new("bear-hunt/{id:long}", PageKind.Html, PageAccess.Anyone),
        new("changelog", PageKind.Html, PageAccess.Anyone),
        new("claims/run/{id:long}", PageKind.Json, PageAccess.User),
        new("events", PageKind.Html, PageAccess.Anyone),
        new("events/{kid:int}", PageKind.Html, PageAccess.Anyone),
        // A valid kingdom id redirects to its events; an invalid one would render the hub with a notice.
        new("events/go", PageKind.Redirect, PageAccess.Anyone),
        new("gift-codes", PageKind.Html, PageAccess.Anyone),
        // The old per-player page forwards to /gift-codes (it is one page now).
        new("gift-codes/me", PageKind.Redirect, PageAccess.Anyone),
        // Owner only until the owner opens it to others: everyone else is told there is no such page (404).
        new("history/quiet", PageKind.Html, PageAccess.Owner),
        new("img/{hash}", PageKind.File, PageAccess.Anyone),
        new("intel", PageKind.Html, PageAccess.Anyone),
        new("intel/compare", PageKind.Html, PageAccess.Anyone),
        new("kingdoms", PageKind.Html, PageAccess.Anyone),
        new("kingdoms/{kid:int}", PageKind.Html, PageAccess.Anyone),
        new("kingdoms/{kid:int}/boards", PageKind.Redirect, PageAccess.Anyone),
        new("kingdoms/{kid:int}/boards/{slug}", PageKind.Html, PageAccess.Anyone),
        new("kingdoms/go", PageKind.Redirect, PageAccess.Anyone),
        // The seeded site has a home kingdom, so /kvk goes to its page (without one it renders the kingdom form).
        new("kvk", PageKind.Redirect, PageAccess.Anyone),
        new("kvk/{kid:int}", PageKind.Html, PageAccess.Anyone),
        new("kvk/go", PageKind.Redirect, PageAccess.Anyone),
        new("kvk/matchups", PageKind.Html, PageAccess.Anyone),
        // S3-b: goes to /account while nav.plans_page_enabled is off (its default); the Plans page itself is unchanged behind that setting.
        new("plans", PageKind.Redirect, PageAccess.Anyone),
        // S3-b: a legacy address, answered by LegacyRedirectMiddleware with a redirect to the page that replaced it.
        new("players", PageKind.Redirect, PageAccess.Anyone),
        new("players/{id}", PageKind.Html, PageAccess.Anyone),
        new("intel/suggest", PageKind.Partial, PageAccess.Anyone),
        new("intel/recents", PageKind.Partial, PageAccess.Anyone),
        new("og/player/{id}.png", PageKind.File, PageAccess.Anyone),
        new("og/alliance/{kid:int}/{tag}.png", PageKind.File, PageAccess.Anyone),
        new("players/compare", PageKind.Html, PageAccess.Anyone),
        // A governor id redirects to the profile; a name goes to the search results.
        new("players/lookup", PageKind.Redirect, PageAccess.Anyone),
        // S3-c: the search moved to /intel; LegacyRedirectMiddleware answers the old address.
        new("players/search", PageKind.Redirect, PageAccess.Anyone),
        // S3-c: the search moved to /intel; LegacyRedirectMiddleware answers the old address.
        new("players/suggest", PageKind.Redirect, PageAccess.Anyone),
        new("privacy", PageKind.Html, PageAccess.Anyone),
        new("privacy/delete-data", PageKind.Html, PageAccess.Anyone),
        new("privacy/remove-player", PageKind.Html, PageAccess.Anyone),
        new("refresh/status", PageKind.Json, PageAccess.Anyone),
        // S3-b: a legacy address, answered by LegacyRedirectMiddleware with a redirect to the page that replaced it.
        new("scout", PageKind.Redirect, PageAccess.Anyone),
        new("sign-ups", PageKind.Html, PageAccess.Anyone),
        new("sign-ups/mine", PageKind.Html, PageAccess.Anyone),
        new("sign-ups/{code}", PageKind.Html, PageAccess.Anyone),
        new("sign-ups/{code}/lineup", PageKind.Html, PageAccess.Anyone),
        new("sign-ups/{code}/lineup/qr.svg", PageKind.File, PageAccess.Anyone),
        new("sign-ups/{code}/qr.svg", PageKind.File, PageAccess.Anyone),
        new("sign-ups/next/{slug}", PageKind.Redirect, PageAccess.Anyone),
        // A guest sees the sign-in page; a signed-in visitor would be sent on to the page they came from.
        new("signin", PageKind.Html, PageAccess.Anyone),
        // Opened without the provider's cookie: the sign-in failed, back to /signin.
        new("signin/callback", PageKind.Redirect, PageAccess.Anyone),
        new("site.webmanifest", PageKind.Json, PageAccess.Anyone),
        new("offline", PageKind.Standalone, PageAccess.Anyone),
        new("sw.js", PageKind.File, PageAccess.Anyone),
        // The error page keeps the status code of the address (404 here), so it is the one Html page that does not answer 200.
        new("status/{code:int}", PageKind.Html, PageAccess.Anyone),
        new("watchlist", PageKind.Html, PageAccess.Anyone),

        // ---- owner area ----
        new("admin", PageKind.Html, PageAccess.Owner),
        new("admin/access", PageKind.Html, PageAccess.Owner),
        new("admin/api-accounts", PageKind.Html, PageAccess.Owner),
        new("admin/audit", PageKind.Html, PageAccess.Owner),
        // A whole database dump: only the headers are read.
        new("admin/backup", PageKind.File, PageAccess.Owner),
        new("admin/bear-hunt", PageKind.Html, PageAccess.Owner),
        new("admin/bear-hunt/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/bear-hunt/{id:long}/import", PageKind.Html, PageAccess.Owner),
        new("admin/blocking", PageKind.Html, PageAccess.Owner),
        new("admin/changelog", PageKind.Html, PageAccess.Owner),
        new("admin/changelog/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/changelog/new", PageKind.Html, PageAccess.Owner),
        // Open to anyone, but the owner's password is already set, so the claim form is closed: a guest is sent on (see
        // Admin_login_and_claim_answer_as_pinned).
        new("admin/claim", PageKind.Redirect, PageAccess.Anyone),
        new("admin/claims", PageKind.Html, PageAccess.Owner),
        new("admin/claims/{id:long}/screenshot", PageKind.File, PageAccess.Owner),
        new("admin/claims/attempts/{id:long}/image/{imageId:long}", PageKind.File, PageAccess.Owner),
        new("admin/controls", PageKind.Html, PageAccess.Owner),
        new("admin/crawler", PageKind.Html, PageAccess.Owner),
        new("admin/crawler/rebuild-status", PageKind.Json, PageAccess.Owner),
        new("admin/data", PageKind.Html, PageAccess.Owner),
        new("admin/data/reset", PageKind.Html, PageAccess.Owner),
        new("admin/data/reset/status", PageKind.Json, PageAccess.Owner),
        new("admin/errors", PageKind.Html, PageAccess.Owner),
        new("admin/errors/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/event-types", PageKind.Html, PageAccess.Owner),
        new("admin/notifications", PageKind.Html, PageAccess.Owner),
        new("admin/notifications/types", PageKind.Html, PageAccess.Owner),
        new("admin/notifications/templates", PageKind.Html, PageAccess.Owner),
        new("admin/notifications/log", PageKind.Html, PageAccess.Owner),
        new("admin/notifications/log.csv", PageKind.File, PageAccess.Owner),
        new("admin/event-types/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/event-types/new", PageKind.Html, PageAccess.Owner),
        new("admin/events", PageKind.Html, PageAccess.Owner),
        new("admin/events/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/events/{id:long}/signups.csv", PageKind.File, PageAccess.Owner),
        new("admin/events/{id:long}/signups/{signupId:long}", PageKind.Html, PageAccess.Owner),
        new("admin/gift-codes", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/code/{codeId:long}/claims", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/exits", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/limits", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/proxies", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/proxies/status", PageKind.Json, PageAccess.Owner),
        new("admin/eligibility", PageKind.Html, PageAccess.Owner),
        new("admin/gift-redeem/settings", PageKind.Redirect, PageAccess.Owner),
        new("admin/history", PageKind.Html, PageAccess.Owner),
        new("admin/keys", PageKind.Html, PageAccess.Owner),
        new("admin/languages", PageKind.Html, PageAccess.Owner),
        // The missing texts as a download.
        new("admin/languages/missing.csv", PageKind.File, PageAccess.Owner),
        // Open to anyone: a guest gets the login form (see Admin_login_and_claim_answer_as_pinned for an owner).
        new("admin/login", PageKind.Html, PageAccess.Anyone),
        new("admin/logs", PageKind.Html, PageAccess.Owner),
        new("admin/password", PageKind.Html, PageAccess.Owner),
        new("admin/plans", PageKind.Html, PageAccess.Owner),
        new("admin/providers", PageKind.Html, PageAccess.Owner),
        new("admin/removals", PageKind.Html, PageAccess.Owner),
        new("admin/schedule-mapping", PageKind.Html, PageAccess.Owner),
        new("admin/settings", PageKind.Html, PageAccess.Owner),
        new("admin/settings/all", PageKind.Html, PageAccess.Owner),
        new("admin/alliances", PageKind.Html, PageAccess.Owner),
        new("admin/alliances/open", PageKind.Redirect, PageAccess.Owner),
        new("admin/alliances/{kid:int}/{tag}/accent", PageKind.Html, PageAccess.Owner),
        new("admin/site-log", PageKind.Html, PageAccess.Owner),
        new("admin/site-log/{id:long}", PageKind.Html, PageAccess.Owner),
        new("admin/status", PageKind.Html, PageAccess.Owner),
        new("admin/style", PageKind.Html, PageAccess.Owner),
        new("admin/trace/{traceId}", PageKind.Html, PageAccess.Owner),
        new("admin/traffic", PageKind.Html, PageAccess.Owner),
        new("admin/usage", PageKind.Html, PageAccess.Owner),
        new("admin/quota", PageKind.Html, PageAccess.Owner),
        new("admin/game-data", PageKind.Html, PageAccess.Owner),
        new("admin/game-data/{slug}", PageKind.Html, PageAccess.Owner),
        new("admin/game-data/{slug}/import", PageKind.Html, PageAccess.Owner),
        new("admin/game-data/{slug}/export.csv", PageKind.File, PageAccess.Owner),
        new("admin/users", PageKind.Html, PageAccess.Owner),
    ];

    /// <summary>The query string (after the <c>?</c>) a sample is opened with; <c>{name}</c> is a value from <see cref="SeededSite.RouteValues"/>.</summary>
    private static readonly Dictionary<string, string> Queries = new()
    {
        ["account/claim"] = "id={id}",
        ["alliances/compare"] = "a={a}&b={b}",
        ["alliances/lookup"] = "kid={kid}&tag={tag}",
        ["alliances/search"] = "q={q}",
        ["alliances/suggest"] = "q={q}",
        ["events/go"] = "kid={kid}",
        ["history/quiet"] = "a={a}",
        ["intel/suggest"] = "q={q}",
        ["kingdoms/{kid:int}/boards"] = "slug={slug}",
        ["kingdoms/go"] = "kid={kid}",
        ["kvk/go"] = "kid={kid}",
        ["players/compare"] = "ids={ids}",
        ["players/lookup"] = "id={id}",
        ["players/search"] = "q={q}",
        ["players/suggest"] = "q={q}",
        ["refresh/status"] = "resourceKey={resourceKey}",
        // The page refuses a request without a status filter.
        ["admin/gift-redeem/code/{codeId:long}/claims"] = "status=success",
    };

    private static readonly Regex Token = new(@"\{(?<name>[A-Za-z]+)(:[^}]*)?\}", RegexOptions.Compiled);

    /// <summary>The address to open for <paramref name="sample"/> on <paramref name="site"/>, with the seeded values filled in.</summary>
    public static string UrlFor(RouteSample sample, SeededSite site)
    {
        var template = sample.Template;
        string Fill(string text) =>
            Token.Replace(
                text,
                m =>
                {
                    var key = $"{template}:{m.Groups["name"].Value}";
                    return site.RouteValues.TryGetValue(key, out var value)
                        ? Uri.EscapeDataString(value)
                        : throw new KeyNotFoundException($"SeededSite.RouteValues has no value '{key}'.");
                }
            );

        if (template == "Home/Index")
            return "/";
        if (template == "Home/Error")
            return "/Home/Error";
        var path = "/" + Fill(template);
        return Queries.TryGetValue(template, out var query) ? path + "?" + Fill(query) : path;
    }

    /// <summary>The status a sample answers with: 200, except the error page, which answers the code in its address.</summary>
    public static int ExpectedStatus(RouteSample sample) =>
        sample.Template is "status/{code:int}" or "account/set-password/{token}" ? 404 : 200;
}
