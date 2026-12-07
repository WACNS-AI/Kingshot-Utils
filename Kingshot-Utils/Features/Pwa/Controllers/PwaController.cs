using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Features.Pwa.Controllers;

/// <summary>
/// The service worker and the offline page (the manifest stays in BrandController). Both are anonymous, so a site that is
/// behind sign-in can still be installed, and neither reads anything about the visitor.
/// </summary>
[AllowAnonymous]
public sealed class PwaController(SafeSiteSettings settings, IFileVersionProvider versions) : Controller
{
    /// <summary>The icons and mark the offline page and the install prompt show; saved when the worker installs.</summary>
    internal static readonly string[] PrecachedImages = ["/img/k/mark-on-dark.svg", "/img/k/icon-192.png"];

    [HttpGet(PwaPaths.Worker)]
    public async Task<IActionResult> Worker(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var script = s.PwaEnabled
            ? PwaWorker.Render(PwaWorker.ConfigFor(s, [PwaPaths.Offline, .. PrecachedImages.Select(p => versions.AddFileVersionToPath(Request.PathBase, p))]))
            : PwaWorker.SelfRemoving;
        // The browser checks this file on every visit; it must never be answered from a cache, and it may control the whole site.
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["Service-Worker-Allowed"] = "/";
        return Content(script, "text/javascript; charset=utf-8");
    }

    [HttpGet(PwaPaths.Offline)]
    public IActionResult Offline()
    {
        // No data and no cookies: it is saved once and shown to anyone, so it carries both languages.
        Response.Headers.CacheControl = "public, max-age=300";
        return View();
    }
}
