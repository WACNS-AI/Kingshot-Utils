using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Plans.Controllers;

/// <summary>
/// Public Plans page (hidden with the rest of the site when it is behind sign-in). Shows names, prices, limits and the
/// features each plan unlocks, never anything about accounts.
/// </summary>
public sealed class PlansController(PlanService plans, CurrentVisitor visitor, FeatureAccessStore features) : Controller
{
    [HttpGet("plans")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var all = await plans.ListAsync(ct);
        var enabled = all.Where(p => p.Enabled).ToList();
        var mine = visitor.UserId is null ? null : await visitor.GetPlanAsync(ct);
        var audiences = await features.GetAllAsync(ct);
        return View(new PlansPageModel(enabled, mine?.Id, Perks(enabled, all, audiences)));
    }

    /// <summary>
    /// Per plan id, the feature keys that plan unlocks, in catalog order: features open to signed-in users (every plan), and features
    /// whose audience is <c>plan:&lt;key&gt;</c> for that plan or a lower-ranked one. Open-to-everyone, owner-only and off features are not perks.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> Perks(
        IReadOnlyList<Plan> shown,
        IReadOnlyList<Plan> all,
        IReadOnlyDictionary<string, string> audiences
    )
    {
        var result = new Dictionary<int, IReadOnlyList<string>>();
        foreach (var plan in shown)
        {
            var keys = new List<string>();
            foreach (var feature in FeatureCatalog.All)
            {
                if (!audiences.TryGetValue(feature.Key, out var audience))
                {
                    continue;
                }

                // Open to every signed-in user (every plan), or the audience names a plan of this rank or lower.
                var parsed = FeatureAudience.ParseOrOwner(audience);
                var unlocked =
                    parsed.Level == AudienceLevel.SignedIn
                    || (
                        parsed.PlanKey is { } planKey
                        && all.FirstOrDefault(p => string.Equals(p.Key, planKey, StringComparison.Ordinal)) is { } required
                        && required.Rank <= plan.Rank
                    );
                if (unlocked)
                {
                    keys.Add(feature.Key);
                }
            }

            result[plan.Id] = keys;
        }

        return result;
    }
}
