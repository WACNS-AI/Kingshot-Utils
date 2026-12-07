using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Me;

[Route("me")]
public sealed class MeController(CurrentVisitor visitor, UserLocaleStore locales, SafeSiteSettings settings) : Controller
{
    /// <summary>
    /// Saves the signed-in user's time zone (<c>timeZone</c>, an IANA id) and/or language (<c>culture</c>). The browser posts the
    /// detected zone once with <c>ifEmpty=true</c> (an existing choice is kept); the account page posts a chosen one without it.
    /// A script call (Accept: application/json) gets JSON; a plain form post is sent back to the account page.
    /// </summary>
    [HttpPost("locale")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Locale(
        [FromForm] string? timeZone,
        [FromForm] string? culture,
        [FromForm] bool ifEmpty,
        CancellationToken ct
    )
    {
        var userId = visitor.UserId!.Value;
        var wantsJson = Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
        var error = false;

        if (!string.IsNullOrWhiteSpace(timeZone))
        {
            var zone = timeZone.Trim();
            if (!UserLocaleStore.IsValidTimeZone(zone))
                error = true;
            else
                await locales.SetTimeZoneAsync(userId, zone, ifEmpty, ct);
        }

        if (!string.IsNullOrWhiteSpace(culture))
        {
            var chosen = SiteCultures.Enabled(await settings.GetAsync(ct)).FirstOrDefault(c => string.Equals(c.Name, culture.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
                error = true;
            else
            {
                await locales.SetCultureAsync(userId, chosen.Name, ct);
                Response.Cookies.Append(
                    CookieRequestCultureProvider.DefaultCookieName,
                    CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(chosen.Name)),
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
        }

        var saved = await locales.GetAsync(userId, ct);
        if (wantsJson)
            return error ? BadRequest(new { error = "invalid" }) : Json(new { culture = saved?.Culture, timeZone = saved?.TimeZoneId });
        return Redirect(error ? "/account?r=timezone#acct-locale" : "/account?r=locale#acct-locale");
    }
}
