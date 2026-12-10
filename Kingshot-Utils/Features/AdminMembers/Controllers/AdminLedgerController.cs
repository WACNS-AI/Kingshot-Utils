using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>Owner-only switch-on ledger (N1): every feature key, whether it is on, who can see it, and when the owner last accepted it in English and in Arabic.</summary>
[Route("admin/ledger")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminLedgerController(FeatureAccessStore access, FeatureAcceptanceStore acceptance) : Controller
{
    private static readonly string[] DoneCodes = ["accepted", "revoked"];
    private static readonly string[] ErrorCodes = ["Feature", "Language"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? filter, string? done, string? error, CancellationToken ct)
    {
        var audiences = await access.GetAllAsync(ct);
        var accepted = await acceptance.GetAllAsync(ct);
        var rows = FeatureCatalog
            .All.Select(f =>
            {
                var audience = audiences[f.Key];
                var parsed = FeatureAudience.TryParse(audience, out var p) ? p : null;
                return new AdminLedgerRow(f.Key, f.Group, audience, parsed, accepted.GetValueOrDefault(f.Key) ?? new Dictionary<string, DateTime>());
            })
            .ToList();
        return View(
            new AdminLedgerPageModel(
                rows,
                AdminLedgerPageModel.Filters.FirstOrDefault(x => string.Equals(x, filter, StringComparison.Ordinal)) ?? "all",
                DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)),
                ErrorCodes.FirstOrDefault(c => string.Equals(c, error, StringComparison.Ordinal))
            )
        );
    }

    /// <summary>Marks one feature accepted in one language (<paramref name="accept"/> true, the default) or takes the mark back. Audited like every owner POST.</summary>
    [HttpPost("accept")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept([FromForm] string? featureKey, [FromForm] string? language, [FromForm] bool accept = true, [FromForm] string? filter = null, CancellationToken ct = default)
    {
        var back = AdminLedgerPageModel.Filters.Contains(filter, StringComparer.Ordinal) && filter != "all" ? $"/admin/ledger?filter={filter}" : "/admin/ledger";
        var join = back.Contains('?') ? "&" : "?";
        try
        {
            if (accept)
            {
                await acceptance.AcceptAsync(featureKey ?? "", language ?? "", ct);
            }
            else
            {
                await acceptance.RevokeAsync(featureKey ?? "", language ?? "", ct);
            }
        }
        catch (FeatureAcceptanceException ex)
        {
            return Redirect($"{back}{join}error={ex.Code}");
        }

        return Redirect($"{back}{join}done={(accept ? "accepted" : "revoked")}");
    }
}
