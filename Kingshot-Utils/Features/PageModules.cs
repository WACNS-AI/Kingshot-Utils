using Microsoft.AspNetCore.Mvc.Rendering;

namespace Kingshot_Utils.Features;

/// <summary>
/// The script modules a page loads on top of <c>core.js</c>. The view or partial that renders the markup a feature works on
/// names the feature (<c>@Html.UseModule(PageModules.Sort)</c>), and the layout writes one <c>&lt;script type="module"&gt;</c> for each
/// at the end of the page. Naming it where the markup is means no page can show a sortable table, a countdown or a fetching
/// notice and forget the script: a shared partial brings its own.
/// </summary>
public static class PageModules
{
    public const string Sort = "sort";
    public const string Countdown = "countdown";
    public const string Poller = "poller";
    public const string Refresh = "refresh";
    public const string Recaptcha = "recaptcha";
    public const string ClaimRun = "claim-run";
    public const string Admin = "admin";
    public const string Signups = "signups";

    /// <summary>The alliance roster's selection bar (js/features/alliance-roster.js).</summary>
    public const string AllianceRoster = "alliance-roster";

    /// <summary>The schedule page's soft refresh (js/features/schedule.js): swaps the list fragment in every <c>schedule.page.refresh_seconds</c>.</summary>
    public const string Schedule = "schedule";

    /// <summary>The Intel page (js/features/intel.js): the "/" key, the autofocus, the type chips and the signed-out visitor's recents.</summary>
    public const string Intel = "intel";

    /// <summary>Marks the "Claimed for you" panel seen when it scrolls into view (js/features/gift-receipts.js).</summary>
    public const string GiftReceipts = "gift-receipts";

    /// <summary>The rename check on /account/verify: repeats the check without a reload (js/features/verify.js).</summary>
    public const string Verify = "verify";

    /// <summary>The "saved in this browser" rows on /account/privacy: shows and clears the device hint and the recents (js/features/my-data.js).</summary>
    public const string MyData = "my-data";

    /// <summary>The "Was this useful?" prompts under verdict lines (js/features/feedback.js): posts the answer and remembers it for the day.</summary>
    public const string Feedback = "feedback";

    /// <summary>The v2 shell's bottom sheet (js/k/sheet.js). A name starting with <c>k/</c> is a v2 module outside js/features/.</summary>
    public const string KSheet = "k/sheet";

    /// <summary>The pass card's share button (js/k/share.js).</summary>
    public const string KShare = "k/share";

    /// <summary>The v2 count-up and line-draw reveal (js/k/reveal.js), for pages with <c>data-reveal</c> markup.</summary>
    public const string KReveal = "k/reveal";

    /// <summary>The v2 rolling countdown (js/k/countdown.js), named by K/_Countdown.</summary>
    public const string KCountdown = "k/countdown";

    /// <summary>The header strip's dismiss button (js/k/strip.js): the x stores the time, and the strip stays hidden for strip.dismiss_hours.</summary>
    public const string KStrip = "k/strip";

    /// <summary>The spotlight search (js/k/spotlight.js).</summary>
    public const string KSpotlight = "k/spotlight";

    private const string KPrefix = "k/";

    private const string ItemsKey = "ks-page-modules";

    /// <summary>
    /// The file of a feature module under wwwroot (<c>/js/features/&lt;name&gt;.js</c>), as the layout links it; a v2 module named
    /// <c>k/&lt;name&gt;</c> is <c>/js/k/&lt;name&gt;.js</c>.
    /// </summary>
    public static string Path(string module) =>
        module.StartsWith(KPrefix, StringComparison.Ordinal) ? $"~/js/{module}.js" : $"~/js/features/{module}.js";

    /// <summary>Marks a feature as needed by the page being rendered. Safe to call again (a partial rendered many times).</summary>
    public static void Use(HttpContext context, string module)
    {
        if (context.Items[ItemsKey] is not SortedSet<string> used)
            context.Items[ItemsKey] = used = new SortedSet<string>(StringComparer.Ordinal);
        used.Add(module);
    }

    /// <summary>The features the page being rendered named, in a fixed order.</summary>
    public static IReadOnlyCollection<string> Used(HttpContext context) => context.Items[ItemsKey] as SortedSet<string> ?? [];

    /// <summary>For a view: <c>@{ Html.UseModule(PageModules.Sort); }</c>.</summary>
    public static void UseModule(this IHtmlHelper html, string module) => Use(html.ViewContext.HttpContext, module);
}
