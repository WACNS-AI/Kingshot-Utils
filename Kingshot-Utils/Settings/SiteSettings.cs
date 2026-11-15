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

    /// <summary>
    /// Anything the crawler fetched (or anything stored, with <see cref="CrawlerRefreshStored"/>) is fetched again after this many
    /// hours. A week by default: the crawler finds names for search; refresh on view keeps viewed data fresh.
    /// </summary>
    public int CrawlerIntervalHours { get; init; } = 168;

    public int CrawlerMaxCallsPerDay { get; init; } = 5000;
    public int CrawlerMaxCallsPerMinute { get; init; } = 60;
    public int CrawlerTickSeconds { get; init; } = 30;

    /// <summary>How many alliances of each kingdom's alliance-power board are crawled (the board holds at most 100).</summary>
    public int CrawlerAlliancesPerKingdom { get; init; } = 100;

    /// <summary>Also keep each kingdom's top-players board (fetched separately only when the kingdom answer lacks it).</summary>
    public bool CrawlerTopPlayers { get; init; } = true;

    /// <summary>Also fetch full details (heroes, gear) of every alliance member, 50 per call.</summary>
    public bool CrawlerPlayerDetails { get; init; } = false;

    /// <summary>
    /// Re-fetch every stored resource older than <see cref="CrawlerIntervalHours"/>, whoever first looked it up. Off by default:
    /// it spends calls on data nobody views; refresh on view covers what people actually open.
    /// </summary>
    public bool CrawlerRefreshStored { get; init; } = false;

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

    /// <summary>Days error-log rows are kept. 0 keeps them forever.</summary>
    public int ErrorLogRetentionDays { get; init; } = 30;

    /// <summary>Days app-log rows are kept. 0 keeps them forever.</summary>
    public int AppLogRetentionDays { get; init; } = 14;

    /// <summary>The lowest log level written to the database log: Information, Warning or Error.</summary>
    public string AppLogMinLevel { get; init; } = "Warning";

    // ---------------------------------------------------------------- quota (Admin → API usage) --

    /// <summary>Days API-call records are kept. 0 keeps them forever.</summary>
    public int ApiCallLogRetentionDays { get; init; } = 90;

    /// <summary>
    /// How often the home job asks for KvK scores while no KvK battle day is running (the scores show none). 0 never asks
    /// outside a KvK; <see cref="HomeScoresRefreshMinutes"/> applies during one.
    /// </summary>
    public int HomeScoresIdleMinutes { get; init; } = 360;

    /// <summary>A KvK battle day counts as running from this many minutes before it starts until this long after it ends.</summary>
    public int KvkGraceMinutes { get; init; } = 60;

    /// <summary>Refresh a stored copy in the background when someone views it and it is older than its popularity allows.</summary>
    public bool RefreshOnView { get; init; } = true;

    /// <summary>Viewed at least this many times in the last 24 hours: "popular".</summary>
    public int RefreshHotViews { get; init; } = 3;

    /// <summary>Popular copies are refreshed on view after this many minutes.</summary>
    public int RefreshHotMinutes { get; init; } = 60;

    /// <summary>Viewed in the last this-many days (but not popular): "recent".</summary>
    public int RefreshWarmDays { get; init; } = 7;

    /// <summary>Recently viewed copies are refreshed on view after this many hours.</summary>
    public int RefreshWarmHours { get; init; } = 6;

    /// <summary>When a bot opens a page whose data is not stored yet, fetch it live (false: the bot gets "not available").</summary>
    public bool BotsMayFetchLive { get; init; } = false;

    /// <summary>Let bot views trigger background refreshes and count towards popularity.</summary>
    public bool BotsTriggerRefresh { get; init; } = false;

    /// <summary>Seconds the background refresher waits to gather players into one batch call (up to 50 per call).</summary>
    public int AutoRefreshBatchSeconds { get; init; } = 5;

    /// <summary>Daily cap on background calls (refresh on view and the home job). The crawler has its own budget.</summary>
    public int BackgroundMaxCallsPerDay { get; init; } = 2000;

    /// <summary>
    /// Background player fetches accept a MightPulse-side copy up to this many minutes old (it costs nothing when MightPulse
    /// already has one). The Refresh button always asks for <see cref="RefreshButtonMaxAgeSeconds"/>.
    /// </summary>
    public int BackgroundMaxAgeMinutes { get; init; } = 30;

    /// <summary>How fresh the Refresh button asks MightPulse to be, in seconds (the API's minimum is 60).</summary>
    public int RefreshButtonMaxAgeSeconds { get; init; } = 60;

    // ---------------------------------------------------------------- gift codes (Admin → Gift codes) --

    /// <summary>The scheduled check of the gift-code sources runs.</summary>
    public bool GiftCodeCheckEnabled { get; init; } = true;

    /// <summary>Minutes between two checks of the sources.</summary>
    public int GiftCodeCheckIntervalMinutes { get; init; } = 60;

    /// <summary>Publish codes from untrusted sources at once too, instead of putting them in the review queue.</summary>
    public bool GiftCodeAutoPublishAll { get; init; } = false;

    /// <summary>A code published within this many hours shows a "New" badge. 0 shows none.</summary>
    public int GiftCodeNewBadgeHours { get; init; } = 48;

    /// <summary>A source marked unavailable (blocked, robots.txt) is tried again after this many hours.</summary>
    public int GiftCodeUnavailableRetryHours { get; init; } = 24;

    /// <summary>How long one source may take to answer, in seconds.</summary>
    public int GiftCodeFetchTimeoutSeconds { get; init; } = 20;

    /// <summary>The official redemption page the list links to.</summary>
    public string GiftCodeRedeemPageUrl { get; init; } = "https://ks-giftcode.centurygame.com/";

    /// <summary>Owner text shown above the code list; null shows the built-in localized line.</summary>
    public string? GiftCodesIntro { get; init; } = null;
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
