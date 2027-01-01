using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <summary>
/// The kingdom page's transfers section. Nothing is rendered when the feed is off, no transfer has started, the visitor may not
/// see transfers, or reading them fails (the section is extra; the page stays up). It never waits for a read.
/// </summary>
public sealed class KingdomTransfersViewComponent(
    TransferService transfers,
    IAccessService access,
    ISettings settings,
    ILogger<KingdomTransfersViewComponent> logger
) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(int kid)
    {
        var ct = HttpContext.RequestAborted;
        try
        {
            if (
                !settings.Current(TransferSettings.Enabled)
                || !await access.CanAsync(TransferService.Feature, ct)
                || await transfers.KingdomAsync(kid, null, wait: false, ct) is not { } vm
            )
                return Content("");
            var top = vm.In.Take(settings.Current(TransferSettings.TopShown)).ToList();
            return View(new KingdomTransfersSectionVm(vm, top, await access.CanAsync("player.lookup", ct)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The transfers of kingdom {Kid} could not be shown", kid);
            return Content("");
        }
    }
}
