using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>
/// The Exits page of the auto-redeem area: how each connection (the server's own and every stored proxy) is doing, and the switch
/// that also keeps the server's own connection in use when proxies are stored.
/// </summary>
[Route("admin/gift-redeem")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminRedeemExitsController(IRedeemExits exits, ISiteSettingsService settings) : Controller
{
    [HttpGet("exits")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(
            new RedeemExitsPageModel(s, exits.Status(s), new RedeemNotices([], done == "saved" ? "saved" : null))
        );
    }

    /// <summary>Saves the "also use the server's own connection" switch; no other setting is touched.</summary>
    [HttpPost("exits/direct")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveDirect([FromForm] bool useDirect, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        if (current.GiftRedeemUseDirect != useDirect)
            await settings.SaveAsync(current with { GiftRedeemUseDirect = useDirect }, ct);
        return Redirect(RedeemAdminPages.Exits + "?done=saved");
    }
}
