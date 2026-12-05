using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Theming;

/// <summary>
/// The signed-in account's saved theme, then a valid <c>k_theme</c> cookie, then the site default. A theme the owner has
/// not enabled, or a value that is not a theme, is skipped; <see cref="ThemeId.Auto"/> is always allowed.
/// </summary>
public sealed class ThemeResolver(SafeSiteSettings settings, IUserPreferenceStore preferences) : IThemeResolver
{
    public const string CookieName = ThemeCookie.Name;

    public async Task<ThemeId> ResolveAsync(HttpContext ctx, CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);

        if (new CurrentVisitor(ctx.User).UserId is { } userId)
        {
            try
            {
                if (await preferences.GetThemeAsync(userId, ct) is { } saved && IsAllowed(site, saved))
                {
                    return saved;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A page must still render when the preference cannot be read; fall through to the cookie.
            }
        }

        if (ctx.Request.Cookies.TryGetValue(CookieName, out var cookie) && ThemeIds.TryParse(cookie, out var chosen) && IsAllowed(site, chosen))
        {
            return chosen;
        }

        return ThemeIds.TryParse(site.DefaultTheme, out var fallback) && IsAllowed(site, fallback) ? fallback : ThemeId.Auto;
    }

    /// <summary>Auto is always allowed; any other theme only while the owner has it enabled.</summary>
    public static bool IsAllowed(SiteSettings site, ThemeId id) =>
        id == ThemeId.Auto || site.EnabledThemes.Contains(ThemeIds.ToAttr(id), StringComparer.Ordinal);
}
