using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Mood;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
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

    private static readonly string[] GatedSections = ["players", "alliances", "gift-codes", "sign-ups", "bear-hunt", "watchlist"];

    public static async Task<ShellModel> BuildAsync(HttpContext ctx, CancellationToken ct)
    {
        var services = ctx.RequestServices;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ShellModelFactory).FullName!);
        var visitor = services.GetRequiredService<CurrentVisitor>();

        var site = await services.GetRequiredService<SafeSiteSettings>().GetAsync(ct);
        var ui = CultureInfo.CurrentUICulture;
        var request = ctx.Request;
        var section = (request.Path.Value ?? "/").Trim('/').Split('/')[0].ToLowerInvariant();
        // A set-password link's token is the page's credential: the sign-in link must not carry it into a URL, a log or a history.
        var returnUrl = request.Path.StartsWithSegments("/account/set-password", StringComparison.OrdinalIgnoreCase)
            ? "/account"
            : $"{request.PathBase}{request.Path}{request.QueryString}";

        var hidden = await HiddenSectionsAsync(services, log, ct);

        // The five destinations; the owner's admin page sits in "More".
        var tabs = SiteNavigation.Build(hidden, visitor.IsOwner);
        // Pages outside the menu (sign-in, errors) mark no tab; the empty section is the home page and marks Home.
        var sectionInMenu = SiteNavigation.IsKnownSection(section);
        var activeTab = sectionInMenu ? SiteNavigation.TabFor(section) : null;

        // The player's own home kingdom (or the site's); no home means no chip. A failed lookup only costs the chip.
        HomeChoice? home = null;
        try
        {
            home = await services.GetRequiredService<HomeKingdomResolver>().ResolveAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Home kingdom unavailable; rendering without the kingdom chip");
        }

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
        // SiteMood answers Calm itself when its sources fail.
        var mood = (await services.GetRequiredService<SiteMood>().GetAsync(ct)).ToAttr();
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

        return new ShellModel(
            ui.Name,
            ui.TextInfo.IsRightToLeft,
            site.NameFor(ui.Name),
            CanonicalOf(ctx),
            tabs,
            activeTab,
            theme,
            mood,
            allianceHue,
            section,
            sectionInMenu,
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
            DateTime.UtcNow
        )
        {
            UnreadAlerts = unreadAlerts,
        };
    }

    /// <summary>
    /// The sections whose feature gate is Hidden. A lookup the owner switched off is not worth a nav slot (a hidden gate means nobody
    /// gets in, not even with a sign-in or plan). If the access rules cannot be read, every gated section is hidden and the page still
    /// renders. Shared with search, so the spotlight hides what the menu hides.
    /// </summary>
    public static async Task<HashSet<string>> HiddenSectionsAsync(IServiceProvider services, ILogger log, CancellationToken ct)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var access = services.GetRequiredService<IAccessService>();
        try
        {
            if (await access.GateAsync("player.lookup", ct) is FeatureGate.Hidden)
                hidden.Add("players");
            if (await access.GateAsync("alliance.lookup", ct) is FeatureGate.Hidden)
                hidden.Add("alliances");
            if (await access.GateAsync(GiftCodeFeatures.List, ct) is FeatureGate.Hidden)
                hidden.Add("gift-codes");
            if (await access.GateAsync(EventFeatures.Signups, ct) is FeatureGate.Hidden)
                hidden.Add("sign-ups");
            if (await access.GateAsync(BearHuntFeatures.View, ct) is FeatureGate.Hidden)
                hidden.Add("bear-hunt");
            if (await access.GateAsync(HistoryFeatures.Watchlist, ct) is FeatureGate.Hidden)
                hidden.Add("watchlist");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Feature access unavailable; hiding the gated links");
            hidden.UnionWith(GatedSections);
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
