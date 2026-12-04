using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Language.Controllers;

[Route("language")]
public sealed class LanguageController(SafeSiteSettings settings) : Controller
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
        }

        // Only ever bounce back inside this site.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(Url.Content("~/"));
    }
}
