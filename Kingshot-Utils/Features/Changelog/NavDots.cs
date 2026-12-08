using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>
/// The "new" dots for one request (spec 7.3): reads the dot window and the visitor's seen marks (database for a signed-in member, the
/// <c>kc_seen</c> cookie otherwise) and says which items carry a dot. Clearing happens when a full page for a dotted item is shown, and
/// writes nothing for a page without a dot. Every failure here means no dots, never an error.
/// </summary>
public sealed class NavDots(ChangelogWindow window, NavSeenStore seenStore, ISettings settings, TimeProvider time, ILogger<NavDots> logger)
{
    /// <summary>The seen key of the What's new link.</summary>
    public const string ChangelogKey = "changelog";

    /// <summary>The dots for this visitor. <paramref name="visibleItems"/> are the menu items drawn; <paramref name="changelogVisible"/> says whether the What's new link is.</summary>
    public async Task<NavDotSet> ComputeAsync(HttpContext http, long? userId, IReadOnlySet<string> visibleItems, bool changelogVisible, CancellationToken ct)
    {
        try
        {
            if (!await settings.GetAsync(ChangelogSettings.Enabled, ct).ConfigureAwait(false))
                return NavDotSet.Empty;
            var entries = await window.GetAsync(ct).ConfigureAwait(false);
            if (entries.Count == 0)
                return NavDotSet.Empty;
            var dotDays = await settings.GetAsync(ChangelogSettings.DotDays, ct).ConfigureAwait(false);
            // Only the entries that name an item or feed the changelog link need a seen lookup; with entries in the window there is one.
            IReadOnlyDictionary<string, DateTime> seen = userId is { } id
                ? await seenStore.GetAsync(id, ct).ConfigureAwait(false)
                : SeenCookie.Parse(http.Request.Cookies[SeenCookie.Name]);
            return DotRules.Compute(entries, time.GetUtcNow().UtcDateTime, dotDays, key => seen.TryGetValue(key, out var at) ? at : null, visibleItems, changelogVisible);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The new-item dots are unavailable; rendering without them");
            return NavDotSet.Empty;
        }
    }

    /// <summary>
    /// True for a request that may clear a dot: a full HTML page fetched with GET that answered 200. HEAD, prefetches and script fetches never clear.
    /// </summary>
    public static bool MayClear(HttpContext http)
    {
        var r = http.Request;
        if (!HttpMethods.IsGet(r.Method) || http.Response.StatusCode != StatusCodes.Status200OK)
            return false;
        if (r.Headers.ContainsKey("X-Requested-With"))
            return false;
        foreach (var name in new[] { "Sec-Purpose", "Purpose", "X-Moz", "X-Purpose" })
            if (r.Headers.TryGetValue(name, out var v) && v.ToString().Contains("prefetch", StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }

    /// <summary>
    /// Marks <paramref name="key"/> seen now: a row for a member, the <c>kc_seen</c> cookie for anyone else (skipped when the response has already
    /// started). Never throws.
    /// </summary>
    public async Task ClearAsync(HttpContext http, long? userId, string key, CancellationToken ct)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            if (userId is { } id)
            {
                await seenStore.UpsertAsync(id, key, now, ct).ConfigureAwait(false);
                return;
            }

            if (http.Response.HasStarted)
                return;
            var map = SeenCookie.Parse(http.Request.Cookies[SeenCookie.Name]).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            map[key] = now;
            http.Response.Cookies.Append(
                SeenCookie.Name,
                SeenCookie.Write(map),
                new CookieOptions
                {
                    Path = "/",
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = http.Request.IsHttps,
                    MaxAge = TimeSpan.FromDays(365),
                    IsEssential = true,
                }
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record that '{Key}' was seen", key);
        }
    }
}
