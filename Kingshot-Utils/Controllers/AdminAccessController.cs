using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Owner-only editor for who may use each gated feature, and the switch that hides the whole site behind sign-in.</summary>
[Route("admin/access")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminAccessController(FeatureAccessStore store, PlanService plans, ISiteSettingsService settings) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "signin-on", "signin-off"];
    private static readonly string[] ErrorCodes = ["Audience"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct)
    {
        var current = await store.GetAllAsync(ct);
        var features = FeatureCatalog.All.Select(f => new AdminAccessFeature(f.Key, current[f.Key])).ToList();
        return View(
            new AdminAccessPageModel(
                features,
                await plans.ListAsync(ct),
                (await settings.GetAsync(ct)).RequireSignIn,
                DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)),
                ErrorCodes.FirstOrDefault(c => string.Equals(c, error, StringComparison.Ordinal))
            )
        );
    }

    [HttpPost("save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] string? featureKey, [FromForm] string? audience, CancellationToken ct)
    {
        if (FeatureCatalog.Find(featureKey) is not { } feature)
        {
            return NotFound();
        }

        try
        {
            await store.SaveAsync(feature.Key, audience ?? "", ct);
        }
        catch (FeatureAccessException)
        {
            return Redirect("/admin/access?error=Audience");
        }

        return Redirect("/admin/access?done=saved");
    }

    /// <summary>Turns "hide the whole site behind sign-in" on or off (audited like every owner POST).</summary>
    [HttpPost("sign-in")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSignIn([FromForm] bool requireSignIn, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(current with { RequireSignIn = requireSignIn }, ct);
        return Redirect(requireSignIn ? "/admin/access?done=signin-on" : "/admin/access?done=signin-off");
    }
}

public sealed record AdminAccessFeature(string Key, string Audience);

public sealed record AdminAccessPageModel(
    IReadOnlyList<AdminAccessFeature> Features,
    IReadOnlyList<Plan> Plans,
    bool RequireSignIn,
    string? Done,
    string? Error
);
