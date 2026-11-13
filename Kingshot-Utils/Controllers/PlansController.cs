using Kingshot_Utils.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Public Plans page. Shows names, prices and limits only, never anything about accounts.</summary>
[AllowAnonymous]
public sealed class PlansController(PlanService plans, CurrentVisitor visitor) : Controller
{
    [HttpGet("plans")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var enabled = (await plans.ListAsync(ct)).Where(p => p.Enabled).ToList();
        var mine = visitor.UserId is null ? null : await visitor.GetPlanAsync(ct);
        return View(new PlansPageModel(enabled, mine?.Id));
    }
}

public sealed record PlansPageModel(IReadOnlyList<Plan> Plans, int? CurrentPlanId);
