using Kingshot_Utils.Access;
using Kingshot_Utils.History;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <summary>
/// The history section of a player, alliance or kingdom page. Nothing is rendered when the feature is off for this visitor,
/// when fewer than two snapshot days exist, or when the history store fails (history is extra; the page stays up).
/// </summary>
public sealed class HistoryViewComponent(HistoryService history, IAccessService access, ILogger<HistoryViewComponent> logger) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(
        string kind,
        long? governorId = null,
        long? uid = null,
        int? kid = null,
        string? tag = null,
        long? aid = null
    )
    {
        var ct = HttpContext.RequestAborted;
        try
        {
            if (!await access.CanAsync(HistoryFeatures.View, ct))
                return Content("");
            switch (kind)
            {
                case "player" when governorId is { } gid:
                    return await history.ForPlayerAsync(gid, uid, ct) is { } p ? View("Player", p) : Content("");
                case "alliance" when kid is { } ak && !string.IsNullOrEmpty(tag):
                    return await history.ForAllianceAsync(ak, tag, aid, ct) is { } a ? View("Alliance", a) : Content("");
                case "kingdom" when kid is { } k:
                    return await history.ForKingdomAsync(k, ct) is { } kd ? View("Kingdom", kd) : Content("");
                default:
                    return Content("");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The {Kind} history could not be shown", kind);
            return Content("");
        }
    }
}
