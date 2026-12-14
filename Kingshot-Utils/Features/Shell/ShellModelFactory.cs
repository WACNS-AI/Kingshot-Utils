using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Changelog;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Mood;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// Works out the <see cref="ShellModel"/> of a request. The one place the shell's feature gates, menu, canonical address,
/// home kingdom and theme are worked out, used by both page layouts (<c>_Layout</c> and <c>_AdminLayout</c>). Never throws for a failed settings, access or home lookup (the page still renders
/// with fewer links); an aborted request is rethrown.
/// </summary>
public static class ShellModelFactory
{
    /// <summary>The mood when none is worked out (the shell's default).</summary>
    public const string CalmMood = "calm";

    /// <summary>The item keys a feature gate can hide: all of them hide when the access rules cannot be read.</summary>
    private static readonly string[] GatedItems =
    [
        "home.schedule",
        "codes.list",
        "alliance.mine",
        "alliance.activity",
        "alliance.signups",
        "alliance.bear",
        "scout.search",
        "scout.compare",
        "scout.targets",
        "kvk.pairings",
        "kvk.opponent",
        MeChangelog,
        MeSignups,
        MeNotifications,
    ];

    /// <summary>The Me menu row for What's new: hidden while the changelog is off or its feature gate is Hidden.</summary>
    private const string MeChangelog = "me.changelog";

    /// <summary>The Me menu row for My sign-ups: hidden while sign-ups are closed to the visitor.</summary>
    private const string MeSignups = "me.signups";

    /// <summary>The Me menu row for Notifications: hidden while the inbox is closed to the visitor.</summary>
    private const string MeNotifications = "me.notifications";

    public static async Task<ShellModel> BuildAsync(HttpContext ctx, CancellationToken ct)
    {
        var services = ctx.RequestServices;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ShellModelFactory).FullName!);
        var visitor = services.GetRequiredService<CurrentVisitor>();

        var site = await services.GetRequiredService<SafeSiteSettings>().GetAsync(ct);
        var ui = CultureInfo.CurrentUICulture;
        var request = ctx.Request;
        var section = (request.Path.Value ?? "/").Trim('/').Split('/')[0].ToLowerInvariant();
        // A set-password link's token and a removal request's status link are capabilities: the sign-in link and the language form must not
        // carry them into a URL, a log or a history (and an unknown and a malformed status link must render the same page).
        var returnUrl = request.Path.StartsWithSegments("/account/set-password", StringComparison.OrdinalIgnoreCase) ? "/account"
            : request.Path.StartsWithSegments("/privacy/removal", StringComparison.OrdinalIgnoreCase) ? "/privacy"
            : $"{request.PathBase}{request.Path}{request.QueryString}";

        var hidden = await HiddenSectionsAsync(services, log, ct);

        // The five destinations (Today, Codes, Alliance, Scout, KvK); account, appearance and admin are the Me menu.
        var tabs = SiteNavigation.Build(hidden, visitor.IsOwner, visitor.UserId is not null);

        // The player's own home kingdom (or the site's); no home means no chip. A failed lookup only costs the chip.
        HomeChoice? home = null;
        Entry.EntryAlliance? myAlliance = null;
        try
        {
            var entry = services.GetRequiredService<Entry.IEntryContext>();
            myAlliance = await entry.AllianceAsync(ct);
            if (await entry.KingdomAsync(ct) is { } kingdom)
            {
                var alliance = myAlliance;
                home = new HomeChoice(
                    kingdom.Kid,
                    alliance is not null && alliance.Kid == kingdom.Kid ? alliance.Tag : null,
                    kingdom.Source == Entry.EntrySource.Personal,
                    kingdom.Source == Entry.EntrySource.Remembered
                );
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Home kingdom unavailable; rendering without the kingdom chip");
        }

        // Which tab and page this request marks. An alliance page marks Alliance only when it is the visitor's own (the resolved alliance).
        var active = SiteNavigation.Resolve(
            request.Path.Value,
            (kid, tag) => SiteNavigation.IsMyAlliance(myAlliance, kid, Uri.UnescapeDataString(tag)),
            pickingAlliance: string.Equals(request.Query["pick"], "mine", StringComparison.OrdinalIgnoreCase)
        );
        var activeTab = active is { } found && tabs.Any(t => t.Id == found.TabId) ? found.TabId : null;
        var activeItem = activeTab is null ? null : active!.ItemKey;

        // The Me menu, without the rows the owner switched off (What's new while the changelog is off).
        var meLinks = SiteNavigation.MeMenu(visitor.UserId is not null, visitor.IsOwner).Where(m => !hidden.Contains(m.Key)).ToList();

        // The "new" dots: which drawn items have an entry the visitor has not seen. A page for a dotted item (or /changelog) shows its dot
        // on this response and clears it for the next one. A failure here only means no dots.
        var dots = NavDotSet.Empty;
        try
        {
            var navDots = services.GetRequiredService<NavDots>();
            var visibleItems = tabs.SelectMany(t => t.Links).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
            dots = await navDots.ComputeAsync(ctx, visitor.UserId, visibleItems, meLinks.Any(m => m.Key == MeChangelog), ct);
            var clearKey = activeItem ?? (request.Path.Value?.TrimEnd('/').Equals("/changelog", StringComparison.OrdinalIgnoreCase) == true ? NavDots.ChangelogKey : null);
            var isChangelogKey = clearKey == NavDots.ChangelogKey;
            if (
                clearKey is not null
                && (isChangelogKey ? dots.Changelog : dots.Has(clearKey))
                && NavDots.MayClear(ctx)
                && Features.ViewAs.ViewAsState.Of(ctx) is null
            )
                await navDots.ClearAsync(ctx, visitor.UserId, clearKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The new-item dots are unavailable; rendering without them");
        }

        // The count on the Codes tab (a failed read only costs the badge).
        var codesBadge = 0;
        if (site.CodesTabBadge && tabs.Any(t => t.Id == SiteNavigation.CodesTab))
            codesBadge = await services.GetRequiredService<GiftCodes.CodesBadge>().CountAsync(site.CodesBadgeFreshHours, ct);

        // Offer sign-in only while there is a provider to sign in with, and not on the sign-in pages themselves.
        var showSignIn =
            visitor.UserId is null && section != "signin" && services.GetRequiredService<AuthProviderStore>().GetAll().Any(p => p.Enabled);

        // The error pages are drawn in this shell too: a theme that cannot be worked out only costs the theme.
        var theme = ThemeId.Auto;
        try
        {
            theme = await services.GetRequiredService<IThemeResolver>().ResolveAsync(ctx, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Theme unavailable; rendering with the automatic theme");
        }
        // A page may set its own mood for this response (a KvK war room in prep or battle); otherwise SiteMood answers, Calm when its sources fail.
        var mood = (PageMood.Get(ctx) ?? await services.GetRequiredService<SiteMood>().GetAsync(ct)).ToAttr();
        // The live edge line on the top and tab bars (spec S5-b2, G6): a failed setting read keeps the line.
        var liveEdge = true;
        try
        {
            liveEdge = await services.GetRequiredService<ISettings>().GetAsync(Kingshot_Utils.Features.Kvk.KvkSettings.WarRoomChromeGlow, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The live edge setting is unavailable; drawing the edge line");
        }
        // The alliance colour of a signed-in member's approved claim; a failed lookup only costs the colour.
        int? allianceHue = null;
        try
        {
            allianceHue = await services.GetRequiredService<AllianceAccentStore>().GetHueForMemberAsync(visitor.UserId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Alliance colour unavailable; rendering with the theme accent");
        }

        // The unread count beside "Notifications" in the account menu: null hides the link (signed out, or the owner switched the page off);
        // a count that cannot be read only costs the number.
        int? unreadAlerts = null;
        if (visitor.UserId is { } alertUserId)
        {
            try
            {
                if (await services.GetRequiredService<IAccessService>().CanAsync(NotifyFeatures.Manage, ct))
                {
                    unreadAlerts = 0;
                    unreadAlerts = await services.GetRequiredService<IInboxCounter>().UnreadAsync(alertUserId, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Unread alerts unavailable; rendering without the count");
            }
        }

        // The header strip (S7-b): its own switches and path rules are checked first, and a failure only costs the strip.
        DayStripVm? dayStrip = null;
        try
        {
            dayStrip = await DayStripForAsync(ctx, services, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Header strip unavailable; rendering without it");
        }

        // The footer "Feedback" link (stage 1): only for a visitor the feedback.send gate allows. It carries the path the visitor is on, so the
        // note can say which page it was written from (only the catalog page key is stored). A gate that cannot be read only costs the link,
        // so the branded error page still draws while the database is down.
        string? feedbackLink = null;
        try
        {
            if (await services.GetRequiredService<IAccessService>().CanAsync(Feedback.FeedbackFeatures.Send, ct))
                feedbackLink = "/feedback?from=" + Uri.EscapeDataString((request.PathBase + request.Path).Value is { Length: > 0 } here ? here : "/");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Feedback gate unavailable; rendering without the footer link");
        }

        return new ShellModel(
            ui.Name,
            ui.TextInfo.IsRightToLeft,
            site.NameFor(ui.Name),
            CanonicalOf(ctx),
            tabs,
            activeTab,
            activeItem,
            theme,
            mood,
            allianceHue,
            section,
            returnUrl,
            PageUrlOf(request),
            site.Banner,
            SiteCultures.Enabled(site),
            home,
            showSignIn,
            visitor.UserId,
            visitor.IsOwner,
            visitor.DisplayName,
            visitor.AvatarUrl,
            DateTime.UtcNow,
            new ShellOptions(site.LanguageButton, site.SubnavStrip, site.TabbarSearchButton, site.CodesTabBadge),
            meLinks,
            codesBadge,
            dots
        )
        {
            UnreadAlerts = unreadAlerts,
            DayStrip = dayStrip,
            LiveEdge = liveEdge,
            FeedbackLink = feedbackLink,
        };
    }

    /// <summary>The strip for this request, or null: off by its switch, on a hidden path, or when the visitor cannot open the calendar.</summary>
    private static async Task<DayStripVm?> DayStripForAsync(HttpContext ctx, IServiceProvider services, CancellationToken ct)
    {
        var settings = services.GetRequiredService<ISettings>();
        if (!await settings.GetAsync(DayStripSettings.Enabled, ct))
            return null;
        if (DayStripBuilder.IsHiddenPath(ctx.Request.Path.Value, await settings.GetAsync(DayStripSettings.HidePaths, ct)))
            return null;
        if (!await services.GetRequiredService<IAccessService>().CanAsync(EventFeatures.Calendar, ct))
            return null;

        var me = await services.GetRequiredService<IMeAccessor>().GetAsync(ct);
        var kid = me.Kingdom?.Kid ?? (await services.GetRequiredService<ISiteSettingsService>().GetAsync(ct)).HomeKingdomId;
        var zone = SchedulePageLogic.Zone(me.TimeZoneId, out _);
        return await services
            .GetRequiredService<DayStripBuilder>()
            .BuildAsync(new DayStripRequest(kid, CultureInfo.CurrentUICulture.Name, zone), ct);
    }

    /// <summary>
    /// The menu item keys the visitor cannot open (<c>CanOpenAsync</c>: not Allowed and not a Preview). A lookup the owner switched off or
    /// restricted beyond this visitor is not worth a menu slot; a previewable page stays linked for visitors who only get the preview. An item
    /// that stands for two features (Search: player and alliance lookup; Compare) hides only when both are closed. If the access rules cannot
    /// be read, every gated item is hidden and the page still renders. Shared with search, so the spotlight hides what the menu hides.
    /// </summary>
    public static async Task<HashSet<string>> HiddenSectionsAsync(IServiceProvider services, ILogger log, CancellationToken ct)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var access = services.GetRequiredService<IAccessService>();
        try
        {
            async Task<bool> Off(string feature) => !await access.CanOpenAsync(feature, ct);

            var playerOff = await Off("player.lookup");
            var allianceOff = await Off("alliance.lookup");
            if (await Off(Kingshot_Utils.Features.Schedule.ScheduleFeatures.View))
                hidden.Add("home.schedule");
            if (await Off(GiftCodeFeatures.List))
                hidden.Add("codes.list");
            if (allianceOff)
                hidden.Add("alliance.mine");
            if (await Off(HistoryFeatures.Quiet))
                hidden.Add("alliance.activity");
            if (await Off(EventFeatures.Signups))
            {
                hidden.Add("alliance.signups");
                hidden.Add(MeSignups);
            }
            if (await Off(BearHuntFeatures.View))
                hidden.Add("alliance.bear");
            if (playerOff && allianceOff)
                hidden.Add("scout.search");
            var playerCompareOff = playerOff || await Off("player.compare");
            var allianceCompareOff = allianceOff || await Off("alliance.compare");
            if (playerCompareOff && allianceCompareOff)
                hidden.Add("scout.compare");
            if (await Off("intel.targets"))
                hidden.Add("scout.targets");
            if (await Off("kvk.matchups"))
                hidden.Add("kvk.pairings");
            if (await Off("kvk.dossier"))
                hidden.Add("kvk.opponent");
            if (await Off(NotifyFeatures.Manage))
                hidden.Add(MeNotifications);
            if (await Off(ChangelogFeatures.View) || !await services.GetRequiredService<ISettings>().GetAsync(ChangelogSettings.Enabled, ct))
                hidden.Add(MeChangelog);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Feature access unavailable; hiding the gated links");
            hidden.UnionWith(GatedItems);
        }

        return hidden;
    }

    /// <summary>
    /// The page's one address for search engines: scheme, host and path as the visitor asked for them and the query (it picks what a
    /// page shows), without tracking tags, the culture and the one-time refresh flag, sorted so the same page always names the same
    /// address. A status page shown in place of the page asked for (404, 429) names the address that was asked for.
    /// </summary>
    private static string CanonicalOf(HttpContext ctx)
    {
        var request = ctx.Request;
        var reExecuted = ctx.Features.Get<IStatusCodeReExecuteFeature>();
        var query = reExecuted is not null ? QueryString.FromUriComponent(reExecuted.OriginalQueryString ?? "") : request.QueryString;
        var kept = QueryHelpers
            .ParseQuery(query.Value)
            .Where(q =>
                !q.Key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
                && q.Key.ToLowerInvariant() is not ("fbclid" or "gclid" or "culture" or "ui-culture" or "refreshed")
            )
            .OrderBy(q => q.Key, StringComparer.Ordinal)
            .SelectMany(q => q.Value.OrderBy(v => v, StringComparer.Ordinal).Select(v => new KeyValuePair<string, string?>(q.Key, v)));
        return Diagnostics.SensitivePaths.Redact(reExecuted is not null
            ? UriHelper.BuildAbsolute(
                request.Scheme,
                request.Host,
                reExecuted.OriginalPathBase,
                reExecuted.OriginalPath,
                QueryString.Create(kept)
            )
            : UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase, request.Path, QueryString.Create(kept)))!;
    }

    /// <summary>The address a link preview names: the page, plus the query keys that decide what a compare page shows.</summary>
    private static string PageUrlOf(HttpRequest request)
    {
        var keys = request.Path.Value?.TrimEnd('/').ToLowerInvariant() switch
        {
            "/players/compare" => new[] { "ids" },
            "/alliances/compare" => new[] { "a", "b" },
            _ => Array.Empty<string>(),
        };
        var url = Diagnostics.SensitivePaths.Redact($"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}");
        return url
            + QueryString.Create(
                keys.Where(request.Query.ContainsKey).SelectMany(k => request.Query[k].Select(v => new KeyValuePair<string, string?>(k, v)))
            );
    }
}
