namespace Kingshot_Utils.Settings;

public sealed record SiteSettings
{
    /// <summary>Cached views are cheap, so a visitor can browse briskly; the limit only guards live API spend.</summary>
    public const int DefaultPerIpPermitsPerMinute = 60;
    public const int MinPerIpPermitsPerMinute = 1;
    public const int MaxPerIpPermitsPerMinute = 600;

    public int? HomeKingdomId { get; init; } = null;
    public string? HomeAllianceTag { get; init; } = null;
    public string SiteName { get; init; } = "Kingshot Utils";
    public string? Banner { get; init; } = null;
    public IReadOnlyList<string> EnabledCultures { get; init; } = ["en", "ar"];
    public string DefaultCulture { get; init; } = "en";
    public int InteractiveDailyReserve { get; init; } = 3000;
    public int PerIpPermitsPerMinute { get; init; } = DefaultPerIpPermitsPerMinute;
    public bool CachedOnlyMode { get; init; } = false;

    /// <summary>Stored copies older than this many hours are due for a background refresh. 0 turns auto-refresh off.</summary>
    public int AutoRefreshAgeHours { get; init; } = 24;

    /// <summary>How often the scheduled job refreshes the home kingdom's KvK scores.</summary>
    public int HomeScoresRefreshMinutes { get; init; } = 5;

    /// <summary>How often the scheduled job refreshes the home kingdom, alliance, KvK and events.</summary>
    public int HomeDataRefreshMinutes { get; init; } = 60;

    /// <summary>How many days refresh_log rows are kept.</summary>
    public int RefreshLogRetentionDays { get; init; } = 30;
}
