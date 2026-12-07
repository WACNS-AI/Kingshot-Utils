using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Entry.Controllers;

/// <summary>
/// The "This device" actions. For now only Forget: it deletes the <c>kc_last</c> cookie so the entry pages stop opening on the
/// last kingdom viewed. The Appearance page that hosts the button is added with the navigation work; the button
/// (<c>_ForgetDevice</c>) sits on the Kingdoms page until then.
/// </summary>
[Route("appearance")]
public sealed class AppearanceController(IEntryContext entry) : Controller
{
    [HttpPost("forget")]
    [AllowAnonymous] // a device is forgotten whether or not anyone is signed in, and while the site is behind sign-in
    [ValidateAntiForgeryToken]
    public IActionResult Forget([FromForm] string? returnUrl)
    {
        entry.Forget(HttpContext);
        // Only ever bounce back inside this site.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect(Url.Content("~/"));
    }
}
