using System.Text.Json.Serialization;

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

    // ---------------------------------------------------------------- crawler (Admin → Crawler) --

    /// <summary>The crawler walks kingdoms → alliances → players and re-fetches stored data. Off until the owner turns it on.</summary>
    public bool CrawlerEnabled { get; init; } = false;

    public CrawlerScope CrawlerScope { get; init; } = CrawlerScope.Home;

    /// <summary>The kingdoms crawled when <see cref="CrawlerScope"/> is <see cref="Settings.CrawlerScope.List"/>.</summary>
    public IReadOnlyList<int> CrawlerKingdoms { get; init; } = [];

    /// <summary>Anything the crawler fetched (or anything stored, with <see cref="CrawlerRefreshStored"/>) is fetched again after this many hours.</summary>
    public int CrawlerIntervalHours { get; init; } = 24;

    public int CrawlerMaxCallsPerDay { get; init; } = 5000;
    public int CrawlerMaxCallsPerMinute { get; init; } = 60;
    public int CrawlerTickSeconds { get; init; } = 30;

    /// <summary>How many alliances of each kingdom's alliance-power board are crawled (the board holds at most 100).</summary>
    public int CrawlerAlliancesPerKingdom { get; init; } = 100;

    /// <summary>Also fetch each kingdom's top-players board.</summary>
    public bool CrawlerTopPlayers { get; init; } = true;

    /// <summary>Also fetch full details (heroes, gear) of every alliance member, 50 per call.</summary>
    public bool CrawlerPlayerDetails { get; init; } = false;

    /// <summary>Re-fetch every stored resource older than <see cref="CrawlerIntervalHours"/>, whoever first looked it up.</summary>
    public bool CrawlerRefreshStored { get; init; } = true;

    /// <summary>Base back-off after a failed or pending fetch; doubles per attempt, capped at the interval.</summary>
    public int CrawlerRetryMinutes { get; init; } = 15;

    // ---------------------------------------------------------------- search --

    public int SearchMinChars { get; init; } = 2;
    public int SearchMaxResults { get; init; } = 25;

    // ---------------------------------------------------------------- request log (Admin → Traffic) --

    public bool RequestLogEnabled { get; init; } = true;

    /// <summary>Days request-log rows are kept. 0 keeps them forever.</summary>
    public int RequestLogRetentionDays { get; init; } = 30;

    public bool RequestLogStaticFiles { get; init; } = true;
    public bool RequestLogBots { get; init; } = true;
    public bool RequestLogOwner { get; init; } = true;
    public bool RequestLogQueryStrings { get; init; } = true;

    // ---------------------------------------------------------------- blocking & audit --

    /// <summary>Shown to a blocked IP; null uses the built-in localized text.</summary>
    public string? IpBlockMessage { get; init; } = null;

    /// <summary>Days audit-log rows are kept. 0 (the default) keeps them forever.</summary>
    public int AuditLogRetentionDays { get; init; } = 0;
}

[JsonConverter(typeof(JsonStringEnumConverter<CrawlerScope>))] // stored by name, so reordering never changes a saved choice
public enum CrawlerScope
{
    /// <summary>Only the home kingdom.</summary>
    Home,

    /// <summary>The kingdoms in <see cref="SiteSettings.CrawlerKingdoms"/>.</summary>
    List,

    /// <summary>Every kingdom MightPulse lists.</summary>
    All,
}
