using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>
/// Target of <c>UseStatusCodePagesWithReExecute("/status/{0}")</c>: a bodiless error response (an unmatched route,
/// the live-API rate limit, ...) is rendered as a localized page inside the site layout, keeping its status code.
/// </summary>
[AllowAnonymous]
[Route("status")]
public sealed class StatusController : Controller
{
    [Route("{code:int}")] // any method: a POST that hits the limit is re-executed as a POST
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Index(int code)
    {
        if (code is < 400 or > 599)
            code = StatusCodes.Status404NotFound;
        Response.StatusCode = code;
        // A request the view-as policy refused: say why, in the owner's own words (Features/ViewAs/ViewAsPolicy.cs).
        if (code == StatusCodes.Status403Forbidden && HttpContext.Items[ViewAs.ViewAsState.BlockItemKey] is ViewAs.ViewAsBlock block)
            return View("ViewAsBlocked", block);
        return code switch
        {
            StatusCodes.Status404NotFound => View("NotFound"),
            StatusCodes.Status429TooManyRequests => View("TooManyRequests"),
            StatusCodes.Status503ServiceUnavailable => View("TakingTooLong", Models.ErrorViewModel.For(HttpContext)),
            _ => View("~/Views/Shared/Error.cshtml", Models.ErrorViewModel.For(HttpContext)),
        };
    }
}
