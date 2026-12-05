using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>
/// The web app manifest, so a phone's "Add to home screen" shows the site's mark and name. Served from
/// code, not a static file, because the name is an owner setting (<see cref="Settings.SiteSettings.SiteName"/>).
/// </summary>
[AllowAnonymous]
public sealed class BrandController(SafeSiteSettings settings, Microsoft.AspNetCore.Mvc.ViewFeatures.IFileVersionProvider versions)
    : Controller
{
    public const string ThemeColor = Kingshot_Utils.Features.Shell.ThemeColors.Night; // the Night ground, as the <meta name="theme-color">
    public const string BackgroundColor = Kingshot_Utils.Features.Shell.ThemeColors.Night; // the Night ground

    /// <summary>The file's path with its content version, so a phone fetches a changed icon instead of a cached one.</summary>
    private string V(string path) => versions.AddFileVersionToPath(Request.PathBase, path);

    [HttpGet("/site.webmanifest")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Manifest(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var name = s.NameFor(s.DefaultCulture).Trim();
        if (name.Length == 0)
            name = "Kingdom Command";
        var manifest = new
        {
            name,
            short_name = name, // the owner's name as it is; the phone shortens it under the icon
            start_url = "/",
            scope = "/",
            display = "standalone",
            theme_color = ThemeColor,
            background_color = BackgroundColor,
            icons = new object[]
            {
                new
                {
                    src = V("/img/k/icon-192.png"),
                    sizes = "192x192",
                    type = "image/png",
                    purpose = "any maskable",
                },
                new
                {
                    src = V("/img/k/icon-512.png"),
                    sizes = "512x512",
                    type = "image/png",
                    purpose = "any maskable",
                },
                new
                {
                    src = V("/img/k/favicon.svg"),
                    sizes = "any",
                    type = "image/svg+xml",
                    purpose = "any",
                },
            },
        };
        return new JsonResult(manifest) { ContentType = "application/manifest+json" };
    }
}
