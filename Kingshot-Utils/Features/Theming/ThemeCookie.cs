namespace Kingshot_Utils.Features.Theming;

/// <summary>The one place the <c>k_theme</c> cookie is written, so every writer sets the same options.</summary>
public static class ThemeCookie
{
    public const string Name = "k_theme";

    public static CookieOptions Options(HttpRequest request) =>
        new()
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            IsEssential = true,
            HttpOnly = true,
            Secure = request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        };

    public static void Write(HttpResponse response, HttpRequest request, ThemeId theme) =>
        response.Cookies.Append(Name, ThemeIds.ToAttr(theme), Options(request));
}
