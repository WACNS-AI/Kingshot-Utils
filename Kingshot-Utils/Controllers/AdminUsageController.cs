using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Every quota setting as typed on the API usage page.</summary>
public sealed class QuotaForm
{
    public int? ApiCallLogRetentionDays { get; set; }
    public int? InteractiveDailyReserve { get; set; }
    public int? BackgroundMaxCallsPerDay { get; set; }
    public int? BackgroundMaxAgeMinutes { get; set; }
    public int? RefreshButtonMaxAgeSeconds { get; set; }
    public bool RefreshOnView { get; set; }
    public int? RefreshHotViews { get; set; }
    public int? RefreshHotMinutes { get; set; }
    public int? RefreshWarmDays { get; set; }
    public int? RefreshWarmHours { get; set; }
    public int? AutoRefreshAgeHours { get; set; }
    public int? AutoRefreshBatchSeconds { get; set; }
    public bool BotsMayFetchLive { get; set; }
    public bool BotsTriggerRefresh { get; set; }
    public int? HomeScoresRefreshMinutes { get; set; }
    public int? HomeScoresIdleMinutes { get; set; }
    public int? KvkGraceMinutes { get; set; }
    public int? HomeDataRefreshMinutes { get; set; }

    public static QuotaForm From(SiteSettings s) =>
        new()
        {
            ApiCallLogRetentionDays = s.ApiCallLogRetentionDays,
            InteractiveDailyReserve = s.InteractiveDailyReserve,
            BackgroundMaxCallsPerDay = s.BackgroundMaxCallsPerDay,
            BackgroundMaxAgeMinutes = s.BackgroundMaxAgeMinutes,
            RefreshButtonMaxAgeSeconds = s.RefreshButtonMaxAgeSeconds,
            RefreshOnView = s.RefreshOnView,
            RefreshHotViews = s.RefreshHotViews,
            RefreshHotMinutes = s.RefreshHotMinutes,
            RefreshWarmDays = s.RefreshWarmDays,
            RefreshWarmHours = s.RefreshWarmHours,
            AutoRefreshAgeHours = s.AutoRefreshAgeHours,
            AutoRefreshBatchSeconds = s.AutoRefreshBatchSeconds,
            BotsMayFetchLive = s.BotsMayFetchLive,
            BotsTriggerRefresh = s.BotsTriggerRefresh,
            HomeScoresRefreshMinutes = s.HomeScoresRefreshMinutes,
            HomeScoresIdleMinutes = s.HomeScoresIdleMinutes,
            KvkGraceMinutes = s.KvkGraceMinutes,
            HomeDataRefreshMinutes = s.HomeDataRefreshMinutes,
        };

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(ApiCallLogRetentionDays)] = (0, 3650),
        [nameof(InteractiveDailyReserve)] = (0, 1_000_000),
        [nameof(BackgroundMaxCallsPerDay)] = (0, 1_000_000),
        [nameof(BackgroundMaxAgeMinutes)] = (1, 1440),
        [nameof(RefreshButtonMaxAgeSeconds)] = (60, 3600),
        [nameof(RefreshHotViews)] = (1, 1000),
        [nameof(RefreshHotMinutes)] = (5, 1440),
        [nameof(RefreshWarmDays)] = (1, 90),
        [nameof(RefreshWarmHours)] = (1, 720),
        [nameof(AutoRefreshAgeHours)] = (0, 2160),
        [nameof(AutoRefreshBatchSeconds)] = (0, 60),
        [nameof(HomeScoresRefreshMinutes)] = (1, 1440),
        [nameof(HomeScoresIdleMinutes)] = (0, 10080),
        [nameof(KvkGraceMinutes)] = (0, 1440),
        [nameof(HomeDataRefreshMinutes)] = (5, 1440),
    };

    public int? Value(string name) => (int?)typeof(QuotaForm).GetProperty(name)!.GetValue(this);
}

public sealed record AdminUsagePageModel(
    string Range,
    ApiUsageSummary Summary,
    UsageDto? Live,
    int BackgroundToday,
    QuotaForm Form,
    SiteSettings Settings,
    IReadOnlyList<string> Errors,
    string? Done
);

/// <summary>Owner-only: where the MightPulse quota goes, and every setting that spends it.</summary>
[Route("admin/usage")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminUsageController(ApiCallLog calls, IMightPulseClient mightPulse, ISiteSettingsService settings, TimeProvider time)
    : Controller
{
    public static readonly string[] RangeOptions = ["24h", "7d", "30d"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? range, string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(await PageAsync(range, QuotaForm.From(s), s, [], done == "saved" ? done : null, ct));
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
        var usage = await mightPulse.GetUsageAsync(ct); // free: /usage is never charged
        return new AdminUsagePageModel(
            range,
            await calls.SummaryAsync(from, now.AddSeconds(1), ct),
            usage.Status == MightPulseStatus.Ok ? usage.Value : null,
            await calls.CallsTodayAsync(ApiCallSource.Background, ct),
            form,
            s,
            errors,
            done
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] QuotaForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = QuotaForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        if (errors.Count > 0)
            return View("Index", await PageAsync(null, form, current, errors, null, ct));

        await settings.SaveAsync(
            current with
            {
                ApiCallLogRetentionDays = form.ApiCallLogRetentionDays!.Value,
                InteractiveDailyReserve = form.InteractiveDailyReserve!.Value,
                BackgroundMaxCallsPerDay = form.BackgroundMaxCallsPerDay!.Value,
                BackgroundMaxAgeMinutes = form.BackgroundMaxAgeMinutes!.Value,
                RefreshButtonMaxAgeSeconds = form.RefreshButtonMaxAgeSeconds!.Value,
                RefreshOnView = form.RefreshOnView,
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
            },
            ct
        );
        return Redirect("/admin/usage?done=saved");
    }
}
