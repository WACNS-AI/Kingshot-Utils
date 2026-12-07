using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>Every quota setting as typed on the API usage page.</summary>
public sealed class QuotaForm
{
    public int? ApiCallLogRetentionDays { get; set; }
    public int? InteractiveDailyReserve { get; set; }
    public int? BackgroundMaxCallsPerDay { get; set; }
    public int? BackgroundMaxAgeMinutes { get; set; }
    public int? RefreshButtonMaxAgeSeconds { get; set; }
    public bool RefreshOnView { get; set; }
    public bool SavedCopyFallback { get; set; }
    public int? SavedCopyMaxAgeDays { get; set; }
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
    public bool MightPulseApiEnabled { get; set; }
    public bool SiteSourceEnabled { get; set; }
    public string? SiteSourceBaseUrl { get; set; }
    public bool SiteSourcePlayers { get; set; }
    public bool SiteSourceAlliances { get; set; }
    public bool SiteSourceKvkScores { get; set; }
    public int? SiteSourcePerMinute { get; set; }
    public int? SiteSourceMaxAgeMinutes { get; set; }
    public int? SiteSourceTimeoutSeconds { get; set; }
    public int? SiteSourceMaxWaitSeconds { get; set; }
    public bool SiteSourceRespectRobots { get; set; }

    public static QuotaForm From(SiteSettings s) =>
        new()
        {
            ApiCallLogRetentionDays = s.ApiCallLogRetentionDays,
            InteractiveDailyReserve = s.InteractiveDailyReserve,
            BackgroundMaxCallsPerDay = s.BackgroundMaxCallsPerDay,
            BackgroundMaxAgeMinutes = s.BackgroundMaxAgeMinutes,
            RefreshButtonMaxAgeSeconds = s.RefreshButtonMaxAgeSeconds,
            RefreshOnView = s.RefreshOnView,
            SavedCopyFallback = s.SavedCopyFallback,
            SavedCopyMaxAgeDays = s.SavedCopyMaxAgeDays,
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
            MightPulseApiEnabled = s.MightPulseApiEnabled,
            SiteSourceEnabled = s.SiteSourceEnabled,
            SiteSourceBaseUrl = s.SiteSourceBaseUrl,
            SiteSourcePlayers = Has(s, MightPulseSiteSource.KindPlayer),
            SiteSourceAlliances = Has(s, MightPulseSiteSource.KindAlliance),
            SiteSourceKvkScores = Has(s, MightPulseSiteSource.KindKvkScores),
            SiteSourcePerMinute = s.SiteSourcePerMinute,
            SiteSourceMaxAgeMinutes = s.SiteSourceMaxAgeMinutes,
            SiteSourceTimeoutSeconds = s.SiteSourceTimeoutSeconds,
            SiteSourceMaxWaitSeconds = s.SiteSourceMaxWaitSeconds,
            SiteSourceRespectRobots = s.SiteSourceRespectRobots,
        };

    private static bool Has(SiteSettings s, string kind) => s.SiteSourceKinds.Contains(kind, StringComparer.OrdinalIgnoreCase);

    /// <summary>The website kinds ticked on the form, in setting form.</summary>
    public IReadOnlyList<string> SiteSourceKinds() =>
        [
            .. new[]
            {
                (SiteSourcePlayers, MightPulseSiteSource.KindPlayer),
                (SiteSourceAlliances, MightPulseSiteSource.KindAlliance),
                (SiteSourceKvkScores, MightPulseSiteSource.KindKvkScores),
            }
                .Where(k => k.Item1)
                .Select(k => k.Item2),
        ];

    /// <summary>The website address, trimmed, when it is an absolute http(s) address; otherwise null.</summary>
    public string? CleanBaseUrl() =>
        Uri.TryCreate(SiteSourceBaseUrl?.Trim().TrimEnd('/'), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(ApiCallLogRetentionDays)] = (0, 3650),
        [nameof(InteractiveDailyReserve)] = (0, 1_000_000),
        [nameof(BackgroundMaxCallsPerDay)] = (0, 1_000_000),
        [nameof(BackgroundMaxAgeMinutes)] = (1, 1440),
        [nameof(RefreshButtonMaxAgeSeconds)] = (60, 3600),
        [nameof(SavedCopyMaxAgeDays)] = (SiteSettings.MinSavedCopyMaxAgeDays, SiteSettings.MaxSavedCopyMaxAgeDays),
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
        [nameof(SiteSourcePerMinute)] = (1, 60),
        [nameof(SiteSourceMaxAgeMinutes)] = (0, 10080),
        [nameof(SiteSourceTimeoutSeconds)] = (1, 120),
        [nameof(SiteSourceMaxWaitSeconds)] = (0, 300),
    };

    public int? Value(string name) => (int?)typeof(QuotaForm).GetProperty(name)!.GetValue(this);
}
