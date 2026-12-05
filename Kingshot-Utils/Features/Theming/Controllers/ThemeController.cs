using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Theming.Controllers;

[Route("theme")]
public sealed class ThemeController(SafeSiteSettings settings, IUserPreferenceStore preferences, CurrentVisitor visitor) : Controller
{
    [HttpPost("")]
    [AllowAnonymous] // the theme switch works on the sign-in page too
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Set([FromForm] string? theme, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (!ThemeIds.TryParse(theme, out var id) || !ThemeResolver.IsAllowed(await settings.GetAsync(ct), id))
        {
            return BadRequest();
        }

        Response.Cookies.Append(
            ThemeResolver.CookieName,
            ThemeIds.ToAttr(id),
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

        if (visitor.UserId is { } userId)
        {
            await preferences.SetThemeAsync(userId, id, ct);
        }

        // Only ever bounce back inside this site (303, so the browser follows with a GET).
        Response.StatusCode = StatusCodes.Status303SeeOther;
        Response.Headers.Location = Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");
        return new EmptyResult();
    }
}
