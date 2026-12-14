using System.Globalization;
using Kingshot_Utils.Features.LowData;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Entry.Controllers;

/// <summary>
/// <c>/appearance</c>: theme, language and "this device" in one page, reachable from the Me menu and the footer. It changes only this
/// device (the theme and language cookies and <c>kc_last</c>), so it needs no account. The theme form posts to <c>/theme</c>, the language
/// buttons to <c>/language/set</c>, and Forget (this controller) deletes <c>kc_last</c>.
/// </summary>
[AllowAnonymous] // theme and language are chosen on the sign-in page too, while the site is behind sign-in
[Route("appearance")]
public sealed class AppearanceController(IEntryContext entry, SafeSiteSettings settings, IThemeResolver themes, ILowData lowData, ISettings catalog) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        var current = ThemeId.Auto;
        try
        {
            current = await themes.ResolveAsync(HttpContext, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A theme that cannot be worked out only costs the preselected radio.
        }

        var allowed = ThemeIds.All.Where(t => ThemeResolver.IsAllowed(site, t)).ToList();
        var returnUrl = "~/appearance";

        // "This device remembers ...": only what the cookie holds (a signed-in player's own home or the site's home is not on the device).
        ForgetDeviceVm? device = null;
        if (await entry.KingdomAsync(ct) is { Source: EntrySource.Remembered } kingdom)
        {
            var alliance = await entry.AllianceAsync(ct);
            device = new ForgetDeviceVm(kingdom.Kid, alliance is { Source: EntrySource.Remembered } a && a.Kid == kingdom.Kid ? a.Tag : null, "/appearance");
        }

        // Low-data card: hidden while the owner has the feature off. The checked choice is this device's own (no cookie is Auto).
        LowDataVm? low = null;
        if (catalog.Current(LowDataSettings.Enabled))
        {
            var chosen = LowDataCookie.Read(Request) ?? LowDataMode.Auto;
            var state = lowData.State(HttpContext);
            low = new LowDataVm(
                chosen,
                state.DeviceAsking,
                state.On,
                catalog.Current(LowDataSettings.CutImages),
                catalog.Current(LowDataSettings.CutFonts),
                catalog.Current(LowDataSettings.CutMotion),
                catalog.Current(LowDataSettings.PollMultiplier)
            );
        }

        return View(new AppearanceVm(new ThemeStudioVm(allowed, current, returnUrl), SiteCultures.Enabled(site), device, low));
    }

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

/// <summary>What the Appearance page draws: the theme form, the languages on offer and (when the device remembers a kingdom) the Forget block.</summary>
public sealed record AppearanceVm(ThemeStudioVm Theme, IReadOnlyList<CultureInfo> Cultures, ForgetDeviceVm? Device, LowDataVm? LowData);

/// <summary>The low-data card: this device's choice, whether the device sends Save-Data, whether low-data is on for this request, and the cuts the owner has switched on.</summary>
public sealed record LowDataVm(LowDataMode Chosen, bool DeviceAsking, bool On, bool Images, bool Fonts, bool Motion, int PollMultiplier);
