using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.FeatureUse.Controllers;

/// <summary>The weekly feature-use counts (owner only): per feature and week, filtered by language and role, plus the settings.</summary>
[Route("admin/feature-use")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminFeatureUseController(FeatureUseCounter counter, FeatureUseStore store, ISettings settings, TimeProvider time) : Controller
{
    public const int MaxWeeks = 52;

    [HttpGet("")]
    public async Task<IActionResult> Index(int? weeks, string? lang, string? role, CancellationToken ct)
    {
        await counter.FlushAsync(ct); // include what was counted in the last few seconds
        var now = time.GetUtcNow().UtcDateTime;
        var shown = Math.Clamp(weeks ?? settings.Current(FeatureUseSettings.WeeksShown), 1, MaxWeeks);
        var first = FeatureUseClassifier.WeekStart(now).AddDays(-7 * (shown - 1));
        var rows = await store.RowsAsync(first, ct);
        var report = FeatureUseReport.Build(rows, now, shown, lang, role);
        return View(
            new AdminFeatureUseVm(
                report,
                shown,
                string.IsNullOrEmpty(lang) ? null : lang,
                FeatureUseClassifier.RoleNames.Contains(role ?? "") ? role : null,
                settings.Current(FeatureUseSettings.Enabled)
            )
        );
    }
}

public sealed record AdminFeatureUseVm(FeatureUseReport Report, int Weeks, string? Lang, string? Role, bool Enabled);
