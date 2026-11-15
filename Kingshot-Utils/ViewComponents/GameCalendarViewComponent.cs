using System.Globalization;
using Kingshot_Utils.Access;
using Kingshot_Utils.Events;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <summary>The game calendar block (daily reset countdown, coming events) on Home and the Events page.</summary>
public sealed class GameCalendarViewComponent(
    GameCalendarService calendar,
    IAccessService access,
    ILogger<GameCalendarViewComponent> logger
) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        try
        {
            if (!await access.CanAsync(EventFeatures.Calendar, ct))
                return Content("");
            var vm = await calendar.GetAsync(CultureInfo.CurrentUICulture, ct);
            ViewData["SignupsAllowed"] = await access.CanAsync(EventFeatures.Signups, ct);
            return View(vm);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The calendar is extra: a broken store never takes Home down.
            logger.LogWarning(ex, "The game calendar could not be shown");
            return Content("");
        }
    }
}
