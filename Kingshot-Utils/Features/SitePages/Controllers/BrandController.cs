using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Pwa;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>
/// The web app manifest, so a phone's "Add to home screen" shows the site's mark and name. Served from
/// code, not a static file, because the name is an owner setting (<see cref="Settings.SiteSettings.SiteName"/>).
/// </summary>
[AllowAnonymous]
public sealed class BrandController(
    SafeSiteSettings settings,
    Microsoft.AspNetCore.Mvc.ViewFeatures.IFileVersionProvider versions,
    FeatureAccessStore access,
    EndpointDataSource endpoints
) : Controller
{
    /// <summary>
    /// App-icon shortcuts: the address, the resource key of the label and the feature whose audience can hide it (null = none).
    /// One is listed only when the page exists and its feature is not off or owner-only, so the list grows as pages land.
    /// </summary>
    private static readonly (string Path, string LabelKey, string? Feature)[] ShortcutCandidates =
    [
        ("/gift-codes", "Pwa.Shortcut.GiftCodes", "giftcodes.list"),
        ("/schedule", "Pwa.Shortcut.Schedule", "schedule.view"),
        ("/notifications", "Pwa.Shortcut.Notifications", "notifications.inbox"),
    ];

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
        var culture = SiteCultures.TryParse(s.DefaultCulture) ?? CultureInfo.GetCultureInfo("en");
        var manifest = new
        {
            id = "/", // the app's identity stays the same if start_url ever changes
            name,
            short_name = name, // the owner's name as it is; the phone shortens it under the icon
            description = PwaText.Get("Pwa.Manifest.Description", culture),
            lang = culture.Name,
            dir = culture.TextInfo.IsRightToLeft ? "rtl" : "ltr",
            categories = new[] { "games", "utilities" },
            start_url = "/?source=pwa",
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
                    purpose = "any",
                },
                new
                {
                    src = V("/img/k/icon-512.png"),
                    sizes = "512x512",
                    type = "image/png",
                    purpose = "any",
                },
                new
                {
                    // The crest with the safe-zone padding a launcher's round or squircle mask needs.
                    src = V("/img/k/icon-maskable-512.png"),
                    sizes = "512x512",
                    type = "image/png",
                    purpose = "maskable",
                },
                new
                {
                    src = V("/img/k/favicon.svg"),
                    sizes = "any",
                    type = "image/svg+xml",
                    purpose = "any",
                },
            },
            shortcuts = await ShortcutsAsync(culture, ct),
        };
        return new JsonResult(manifest) { ContentType = "application/manifest+json" };
    }

    private async Task<object[]> ShortcutsAsync(CultureInfo culture, CancellationToken ct)
    {
        IReadOnlyDictionary<string, string>? audiences = null;
        try
        {
            audiences = await access.GetAllAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The manifest must still be served; without the audiences no shortcut is hidden for that reason.
        }

        var routes = endpoints
            .Endpoints.OfType<RouteEndpoint>()
            .Select(e => "/" + (e.RoutePattern.RawText ?? "").Trim('/'))
            .ToList();
        var list = new List<object>();
        foreach (var (path, labelKey, feature) in ShortcutCandidates)
        {
            if (!routes.Any(r => r == path || r.StartsWith(path + "/", StringComparison.Ordinal)))
                continue;
            if (
                feature is not null
                && audiences is not null
                && audiences.TryGetValue(feature, out var audience)
                && audience is Audiences.Off or Audiences.Owner
            )
                continue;
            var label = PwaText.Get(labelKey, culture);
            list.Add(new { name = label, short_name = label, url = path + "?source=pwa" });
        }
        return [.. list];
    }
}
