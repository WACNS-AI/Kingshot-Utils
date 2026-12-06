using Kingshot_Utils.Audit;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.ViewAs.Controllers;

/// <summary>Stop: ends the owner's view and goes back to the admin Users page. Allowed in every mode (the policy lets it through).</summary>
[Route("view-as")]
[AllowAnonymous] // it is the target's principal while viewing; the session itself is the authority, and without one this only redirects
public sealed class ViewAsController(ViewAsService viewAs, IAntiforgery antiforgery) : Controller
{
    /// <summary>
    /// The antiforgery token is checked by hand, and only while a view is open. The Stop form's token is minted as the target; once
    /// the view has already ended (expired, revoked) the request runs as the owner, the token no longer matches, and the stock
    /// filter would answer a bare 400. With no view there is nothing to stop, so this only redirects and changes nothing.
    /// </summary>
    [HttpPost("stop")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Stop(CancellationToken ct)
    {
        if (ViewAsState.Of(HttpContext) is null)
            return Redirect("/");

        if (!await antiforgery.IsRequestValidAsync(HttpContext))
            return BadRequest();

        await viewAs.StopAsync(HttpContext, ct);
        return Redirect("/admin/users");
    }
}
