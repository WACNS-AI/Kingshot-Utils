using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Eligibility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>
/// Owner-only: the eligibility rule per action (who may register codes, redeem, claim all, sign up, run officer actions), a
/// "preview this rule" box, and the rule cache lifetime. Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/eligibility")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminEligibilityController(EligibilityRuleStore rules, EligibilityPreview preview) : Controller
{
    private static readonly string[] DoneCodes = ["saved"];
    private static readonly string[] ErrorCodes = ["MinLevel", "OtherMinLevel", "Scope", "MinRole", "OnUnknown", "Alliances"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, string? action, string? @as, string? id, string? target, CancellationToken ct)
    {
        var all = await rules.ListAsync(ct);
        var chosen = all.FirstOrDefault(r => r.ActionKey == action)?.ActionKey ?? all.FirstOrDefault()?.ActionKey ?? "";
        var kind = EligibilityPreview.Visitors.FirstOrDefault(v => v == @as) ?? "visitor";
        var result = !string.IsNullOrWhiteSpace(action) || !string.IsNullOrWhiteSpace(id) ? await preview.RunAsync(chosen, kind, id, target, ct) : null;
        return View(await PageAsync(error is null ? [] : [error], done, null, result, chosen, kind, id, target, ct));
    }

    private async Task<AdminEligibilityPageModel> PageAsync(
        IReadOnlyList<string> errors,
        string? done,
        EligibilityRule? attempted,
        EligibilityPreviewResult? result,
        string action,
        string kind,
        string? id,
        string? target,
        CancellationToken ct
    ) =>
        new(
            (await rules.ListAsync(ct)).Select(r => attempted is not null && attempted.ActionKey == r.ActionKey ? attempted : r).ToList(),
            await rules.MissingSeedKeysAsync(ct),
            // The error codes come from this controller, but a query string can carry anything: show known codes only.
            errors.Where(ErrorCodes.Contains).ToList(),
            attempted,
            DoneCodes.FirstOrDefault(c => c == done),
            result,
            action,
            kind,
            id,
            target
        );

    [HttpPost("save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(
        [FromForm] string? actionKey,
        [FromForm] string? enabled,
        [FromForm] string? minLevel,
        [FromForm] string? ownOnly,
        [FromForm] string? otherMinLevel,
        [FromForm] string? scope,
        [FromForm] int? minRole,
        [FromForm] string? onUnknown,
        [FromForm] string? alliances,
        CancellationToken ct
    )
    {
        var attempt = new EligibilityRule(
            actionKey ?? "",
            enabled == "true",
            minLevel ?? "",
            ownOnly == "true",
            otherMinLevel ?? "",
            scope ?? "",
            minRole,
            onUnknown ?? "",
            alliances,
            false,
            DateTime.UtcNow
        );
        var (result, error) = await rules.SaveAsync(attempt, ct);
        return result switch
        {
            RuleSaveResult.Saved => Redirect("/admin/eligibility?done=saved"),
            RuleSaveResult.Missing => NotFound(),
            _ => View("Index", await PageAsync([error ?? ""], null, attempt, null, attempt.ActionKey, "visitor", null, null, ct)),
        };
    }
}
