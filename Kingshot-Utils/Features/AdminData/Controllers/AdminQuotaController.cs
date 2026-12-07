using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>
/// Admin, Data sources, Quota planner: what every MightPulse-calling feature costs against what the keys allow. Staff can read it, a manager
/// included, and run the what-if (a GET: nothing is saved). The page's settings form is the generic one, which only the owner can save, so
/// nothing that changes how calls are spent is reachable from here for anyone else.
/// </summary>
[Route("admin/quota")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminQuotaController(IQuotaPlanner planner, IEnumerable<IQuotaConsumer> consumers, QuotaPlanStore store, ApiKeyUsageService keyUsage, TimeProvider time)
    : Controller
{
    public const int HistoryDays = 14;

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery(Name = "on")] string[]? on, string? whatif, CancellationToken ct)
    {
        // The limits come from the last finished check; the first visit starts one in the background and the numbers fill in on the next view.
        keyUsage.StartFirstCheckIfNeeded();
        IReadOnlyDictionary<string, bool>? whatIf = null;
        if (whatif == "1")
        {
            var ticked = (on ?? []).ToHashSet(StringComparer.Ordinal);
            whatIf = consumers.Select(c => c.FeatureKey).Distinct().ToDictionary(k => k, ticked.Contains, StringComparer.Ordinal);
        }

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var plan = await planner.BuildAsync(whatIf, ct);
        return View(new AdminQuotaPageModel(plan, await store.HistoryAsync(today, HistoryDays, ct), HistoryDays));
    }
}
