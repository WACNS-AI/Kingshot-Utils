using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <summary>
/// Admin > Settings: the read-only "Card preview" of Home's briefing (S9-b, spec 8.3). Runs the ranker for the signed-in owner, over stored data only, and
/// lists every candidate with its weight, urgency, personal lift and score, and whether it was kept, so a weight can be judged before leaving the page.
/// </summary>
public sealed class HomeBriefPreviewViewComponent(ILogger<HomeBriefPreviewViewComponent> logger, IMeAccessor meAccessor, IAccessService access, IGiftCardBuilder gifts, BriefingService briefing) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        var me = await meAccessor.GetAsync(ct);
        if (me.Visitor != MeVisitor.Owner)
            return Content("");
        try
        {
            using var stored = StoredOnly.Use();
            Kingshot_Utils.Features.GiftCodes.GiftCardVm? gift = null;
            if (me.Governor is not null && await access.CanAsync(GiftCodeFeatures.List, ct))
                gift = await gifts.BuildAsync(me, MyCommandService.GiftOptions, ct);
            return View(await briefing.PreviewAsync(me, gift, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A broken preview must never take the settings page down.
            logger.LogWarning(ex, "Home card preview failed");
            return Content("");
        }
    }
}
