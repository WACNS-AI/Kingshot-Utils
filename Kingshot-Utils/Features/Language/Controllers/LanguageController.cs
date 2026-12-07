using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Language.Controllers;

[Route("language")]
public sealed class LanguageController(
    SafeSiteSettings settings,
    CurrentVisitor visitor,
    UserLocaleStore locales,
    ILogger<LanguageController> logger
) : Controller
{
    [HttpPost("set")]
    [AllowAnonymous] // the sign-in page's language switch works while the site is behind sign-in
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Set([FromForm] string? culture, [FromForm] string? returnUrl, CancellationToken ct)
    {
        var enabled = SiteCultures.Enabled(await settings.GetAsync(ct));
        var chosen = enabled.FirstOrDefault(c => string.Equals(c.Name, culture?.Trim(), StringComparison.OrdinalIgnoreCase))?.Name;
        if (chosen is not null)
        {
            Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(chosen)),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    IsEssential = true,
                    HttpOnly = true,
                    Secure = Request.IsHttps,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                }
            );
            // A signed-in choice is also saved, so a new device starts in the same language. The cookie already works without it.
            // A read-only view-as session never writes to the viewed account (the cookie above is the owner's own browser).
            if (visitor.UserId is { } userId && ViewAs.ViewAsState.Of(HttpContext)?.Session.Mode != ViewAs.ViewAsMode.ReadOnly)
            {
                try
                {
                    await locales.SetCultureAsync(userId, chosen, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Saved language could not be stored for user {UserId}", userId);
                }
            }
        }

        // Only ever bounce back inside this site.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(Url.Content("~/"));
    }
}
