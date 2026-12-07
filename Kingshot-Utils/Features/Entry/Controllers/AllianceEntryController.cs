using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Entry.Controllers;

/// <summary>
/// <c>/alliance</c>, the singular entry: straight to the alliance this visitor means (own home, last viewed, or the site's), so there
/// is no empty tag box. Without one it goes to the alliances page, whose lookup is the pick panel until the new navigation lands.
/// </summary>
[Route("alliance")]
public sealed class AllianceEntryController(IEntryContext entry) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        await entry.AllianceAsync(ct) is { } a
            ? Redirect($"/alliances/{a.Kid.ToString(CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(a.Tag)}")
            : Redirect("/alliances");
}
