using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>Puts the account's saved theme on the browser that just signed in, so the next page already shows it.</summary>
internal static class SignInTheme
{
    /// <summary>A failed read leaves the cookie as it was: the theme is cosmetic and signing in must not fail because of it.</summary>
    public static async Task ApplyAsync(HttpContext http, IUserPreferenceStore preferences, long userId, CancellationToken ct)
    {
        try
        {
            if (await preferences.GetThemeAsync(userId, ct) is { } saved)
                ThemeCookie.Write(http.Response, http.Request, saved);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // cosmetic
        }
    }
}
