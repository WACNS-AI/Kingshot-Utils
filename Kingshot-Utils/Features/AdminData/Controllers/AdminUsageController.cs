using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Features.AdminData;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>Owner-only: where the MightPulse quota goes, and every setting that spends it.</summary>
[Route("admin/usage")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminUsageController(ApiCallLog calls, ApiKeyUsageService keyUsage, ISiteSettingsService settings, TimeProvider time, Kingshot_Utils.Features.Quota.IQuotaGate gate)
    : Controller
{
    public static readonly string[] RangeOptions = ["24h", "7d", "30d"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? range, string? done, CancellationToken ct)
    {
        // The page shows the last finished check only; the first visit (no check yet) starts one in the background.
        keyUsage.StartFirstCheckIfNeeded();
        var s = await settings.GetAsync(ct);
        return View(await PageAsync(range, QuotaForm.From(s), s, [], done is "saved" or "checking" ? done : null, ct));
    }

    /// <summary>Starts a usage check in the background. Returns to the Status tab when asked to (the only other place with the button).</summary>
    [HttpPost("check")]
    [ValidateAntiForgeryToken]
    public IActionResult CheckUsage([FromForm] string? returnUrl)
    {
        keyUsage.StartCheck();
        return Redirect((returnUrl == "/admin/status" ? "/admin/status" : "/admin/usage") + "?done=checking");
    }

    private async Task<AdminUsagePageModel> PageAsync(
        string? range,
        QuotaForm form,
        SiteSettings s,
        IReadOnlyList<string> errors,
        string? done,
        CancellationToken ct
    )
    {
        range = RangeOptions.Contains(range) ? range! : "24h";
        var now = time.GetUtcNow().UtcDateTime;
        var from =
            now
            - range switch
            {
                "7d" => TimeSpan.FromDays(7),
                "30d" => TimeSpan.FromDays(30),
                _ => TimeSpan.FromHours(24),
            };
        return new AdminUsagePageModel(
            range,
            await calls.SummaryAsync(from, now.AddSeconds(1), ct),
            keyUsage.Last?.Summary ?? new ApiKeyUsageSummary([], 0, 0, 0, 0, 0),
            keyUsage.Status(),
            await calls.CallsTodayAsync(ApiCallSource.Background, ct),
            await calls.SiteCallsTodayAsync(ct),
            form,
            s,
            errors,
            done
        );
    }

    // Owner only: SiteSourceBaseUrl is fetched server-side, so a manager could aim it at internal addresses (SSRF).
    [HttpPost("settings")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] QuotaForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = QuotaForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        if (form.CleanBaseUrl() is null)
            errors.Add(nameof(QuotaForm.SiteSourceBaseUrl));
        if (errors.Count > 0)
            return View("Index", await PageAsync(null, form, current, errors, null, ct));

        var next = current with
        {
            ApiCallLogRetentionDays = form.ApiCallLogRetentionDays!.Value,
            InteractiveDailyReserve = form.InteractiveDailyReserve!.Value,
            BackgroundMaxCallsPerDay = form.BackgroundMaxCallsPerDay!.Value,
            BackgroundMaxAgeMinutes = form.BackgroundMaxAgeMinutes!.Value,
            RefreshButtonMaxAgeSeconds = form.RefreshButtonMaxAgeSeconds!.Value,
            RefreshOnView = form.RefreshOnView,
            SavedCopyFallback = form.SavedCopyFallback,
            SavedCopyMaxAgeDays = form.SavedCopyMaxAgeDays!.Value,
            RefreshHotViews = form.RefreshHotViews!.Value,
            RefreshHotMinutes = form.RefreshHotMinutes!.Value,
            RefreshWarmDays = form.RefreshWarmDays!.Value,
            RefreshWarmHours = form.RefreshWarmHours!.Value,
            AutoRefreshAgeHours = form.AutoRefreshAgeHours!.Value,
            AutoRefreshBatchSeconds = form.AutoRefreshBatchSeconds!.Value,
            BotsMayFetchLive = form.BotsMayFetchLive,
            BotsTriggerRefresh = form.BotsTriggerRefresh,
            HomeScoresRefreshMinutes = form.HomeScoresRefreshMinutes!.Value,
            HomeScoresIdleMinutes = form.HomeScoresIdleMinutes!.Value,
            KvkGraceMinutes = form.KvkGraceMinutes!.Value,
            HomeDataRefreshMinutes = form.HomeDataRefreshMinutes!.Value,
            MightPulseApiEnabled = form.MightPulseApiEnabled,
            SiteSourceEnabled = form.SiteSourceEnabled,
            SiteSourceBaseUrl = form.CleanBaseUrl()!,
            SiteSourceKinds = form.SiteSourceKinds(),
            SiteSourcePerMinute = form.SiteSourcePerMinute!.Value,
            SiteSourceMaxAgeMinutes = form.SiteSourceMaxAgeMinutes!.Value,
            SiteSourceTimeoutSeconds = form.SiteSourceTimeoutSeconds!.Value,
            SiteSourceMaxWaitSeconds = form.SiteSourceMaxWaitSeconds!.Value,
            SiteSourceRespectRobots = form.SiteSourceRespectRobots,
        };
        if (await gate.GuardAsync(HttpContext, new Kingshot_Utils.Features.Quota.SettingsChange(next), ct) is { } check)
            return this.QuotaCheckPage(check, "/admin/usage");
        await settings.SaveAsync(next, ct);
        return Redirect("/admin/usage?done=saved");
    }
}
