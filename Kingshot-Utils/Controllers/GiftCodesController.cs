using Kingshot_Utils.Access;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>One code on the public list. <see cref="IsNew"/>: published within the owner's "new" window.</summary>
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew);

/// <param name="Intro">The owner's text above the list, or null for the built-in line.</param>
public sealed record GiftCodesPageVm(IReadOnlyList<GiftCodeCard> Codes, string RedeemPageUrl, string? Intro);

/// <summary>The public list of active gift codes.</summary>
[Route("gift-codes")]
public sealed class GiftCodesController(GiftCodeStore codes, SafeSiteSettings settings, TimeProvider time) : Controller
{
    [HttpGet("")]
    [RequireFeature(GiftCodeFeatures.List)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var window = TimeSpan.FromHours(Math.Clamp(s.GiftCodeNewBadgeHours, 0, 720));
        var cards = (await codes.ActiveAsync(ct))
            .Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, window > TimeSpan.Zero && c.PublishedUtc is { } p && now - p < window))
            .ToList();
        return View(
            new GiftCodesPageVm(cards, s.GiftCodeRedeemPageUrl, string.IsNullOrWhiteSpace(s.GiftCodesIntro) ? null : s.GiftCodesIntro)
        );
    }
}
