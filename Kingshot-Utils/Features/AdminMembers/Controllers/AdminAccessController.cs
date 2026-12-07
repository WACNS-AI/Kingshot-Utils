using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>Owner-only editor for who may use each gated feature, and the switch that hides the whole site behind sign-in.</summary>
[Route("admin/access")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminAccessController(FeatureAccessStore store, PlanService plans, ISiteSettingsService settings, SettingsSnapshot snapshot) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "signin-on", "signin-off", "bulk"];
    private static readonly string[] ErrorCodes = ["Audience"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct)
    {
        var current = await store.GetAllAsync(ct);
        var allPlans = await plans.ListAsync(ct);
        var minRank = Math.Clamp(snapshot.Current.MeOfficerMinRank, SiteSettings.MinMeOfficerRank, SiteSettings.MaxMeOfficerRank);
        var defaultRank = allPlans.FirstOrDefault(p => p.IsDefault)?.Rank ?? 0;
        var subjects = new[]
        {
            AudienceSubject.SignedOut(minRank),
            AudienceSubject.SignedInUser(defaultRank, minRank),
            AudienceSubject.VerifiedUser(defaultRank, minRank),
        };
        var features = FeatureCatalog
            .All.Select(f =>
            {
                var audience = current[f.Key];
                FeatureAudience? parsed = FeatureAudience.TryParse(audience, out var p) ? p : null;
                // An audience that cannot be read behaves as owner only, so that is what the effective column shows.
                var used = parsed ?? FeatureAudience.OwnerOnly;
                var required = used.PlanKey is { } pk ? allPlans.FirstOrDefault(x => string.Equals(x.Key, pk, StringComparison.Ordinal)) : null;
                var effective = subjects.Select(s => AudienceEvaluator.Evaluate(used, s, required).GetType().Name).ToList();
                return new AdminAccessFeature(f.Key, audience, f.Group, f.Previewable, f.Sensitivity, parsed, effective);
            })
            .ToList();
        return View(
            new AdminAccessPageModel(
                features,
                allPlans,
                (await settings.GetAsync(ct)).RequireSignIn,
                DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)),
                ErrorCodes.FirstOrDefault(c => string.Equals(c, error, StringComparison.Ordinal))
            )
        );
    }

    /// <summary>Saves one feature. The form posts a level and an optional plan; a full <paramref name="audience"/> string (the grammar) is accepted too.</summary>
    [HttpPost("save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(
        [FromForm] string? featureKey,
        [FromForm] string? audience,
        [FromForm] string? level,
        [FromForm] string? alsoPlan,
        CancellationToken ct
    )
    {
        if (FeatureCatalog.Find(featureKey) is not { } feature)
        {
            return NotFound();
        }

        try
        {
            await store.SaveAsync(feature.Key, audience ?? Compose(level, alsoPlan), ct);
        }
        catch (FeatureAccessException)
        {
            return Redirect("/admin/access?error=Audience");
        }

        return Redirect("/admin/access?done=saved");
    }

    /// <summary>Gives every shield and burn key the same audience in one step (the owner moves the three together). Audited like every owner POST.</summary>
    [HttpPost("bulk-sensitive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkSensitive([FromForm] string? level, [FromForm] string? alsoPlan, CancellationToken ct)
    {
        var keys = FeatureCatalog.All.Where(f => f.Sensitivity == FeatureSensitivity.ShieldBurn).Select(f => f.Key).ToList();
        try
        {
            await store.SaveManyAsync(keys, Compose(level, alsoPlan), ct);
        }
        catch (FeatureAccessException)
        {
            return Redirect("/admin/access?error=Audience");
        }

        return Redirect("/admin/access?done=bulk");
    }

    private static string Compose(string? level, string? alsoPlan) =>
        Audiences.TryLevel(level ?? "", out var parsed) ? Audiences.Compose(parsed, string.IsNullOrEmpty(alsoPlan) ? null : alsoPlan) : "";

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
