using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.LowData.Controllers;

/// <summary><c>POST /lowdata</c>: remembers this device's low-data choice (on, off, or auto) in a cookie. No account, no database.</summary>
[Route("lowdata")]
public sealed class LowDataController : Controller
{
    [HttpPost("")]
    [AllowAnonymous] // like the theme switch, it works while the site is behind sign-in
    [ValidateAntiForgeryToken]
    public IActionResult Set([FromForm] string? mode, [FromForm] string? returnUrl)
    {
        if (!LowDataModes.TryParse(mode, out var chosen))
            return BadRequest();

        LowDataCookie.Write(Response, Request, chosen);

        // Only ever bounce back inside this site (303, so the browser follows with a GET).
        Response.StatusCode = StatusCodes.Status303SeeOther;
        Response.Headers.Location = Url.IsLocalUrl(returnUrl) ? Url.Content(returnUrl!) : Url.Content("~/");
        return new EmptyResult();
    }
}
