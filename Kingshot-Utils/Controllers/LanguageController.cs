using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("language")]
public sealed class LanguageController(ISiteSettingsService settings) : Controller
{
    [HttpPost("set")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Set([FromForm] string? culture, [FromForm] string? returnUrl, CancellationToken ct)
    {
        var enabled = (await settings.GetAsync(ct)).EnabledCultures;
        var chosen = enabled.FirstOrDefault(c => string.Equals(c, culture?.Trim(), StringComparison.OrdinalIgnoreCase));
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
                });
        }

        // Only ever bounce back inside this site.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(Url.Content("~/"));
    }
}
