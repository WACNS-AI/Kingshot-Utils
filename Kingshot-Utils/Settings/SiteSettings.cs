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
    public string SiteName { get; init; } = "Kingdom Command";

    /// <summary>Site name per language, keyed by two-letter code. A language with no non-blank entry shows <see cref="SiteName"/>.</summary>
    public IReadOnlyDictionary<string, string> LocalizedSiteNames { get; init; } =
        new Dictionary<string, string> { ["ar"] = "قيادة المملكة" };

    /// <summary>The site name for a culture: its language's localized name if set and not blank, otherwise <see cref="SiteName"/>.</summary>
    public string NameFor(string cultureName)
    {
        var language = cultureName.Split('-')[0];
        return LocalizedSiteNames is { } names && names.TryGetValue(language, out var localized) && !string.IsNullOrWhiteSpace(localized)
            ? localized
            : SiteName;
    }

    public string? Banner { get; init; } = null;
    public IReadOnlyList<string> EnabledCultures { get; init; } = ["en", "ar"];
    public string DefaultCulture { get; init; } = "en";
    public int InteractiveDailyReserve { get; init; } = 3000;
    public int PerIpPermitsPerMinute { get; init; } = DefaultPerIpPermitsPerMinute;
    public bool CachedOnlyMode { get; init; } = false;

    /// <summary>
    /// Hide the whole site behind sign-in (Admin → Feature access): visitors who are not signed in see only the sign-in
    /// page, the owner's login, privacy and status pages and the brand files. Off by default.
    /// </summary>
    public bool RequireSignIn { get; init; } = false;

    /// <summary>Stored copies older than this many hours are due for a background refresh. 0 turns auto-refresh off.</summary>
    public int AutoRefreshAgeHours { get; init; } = 24;

    /// <summary>How often the scheduled job refreshes the home kingdom's KvK scores.</summary>
    public int HomeScoresRefreshMinutes { get; init; } = 5;

    /// <summary>How often the scheduled job refreshes the home kingdom, alliance, KvK and events.</summary>
    public int HomeDataRefreshMinutes { get; init; } = 60;

    /// <summary>How many days refresh_log rows are kept. 0 keeps them forever.</summary>
    public int RefreshLogRetentionDays { get; init; } = 30;

    // ---------------------------------------------------------------- owner overview (Admin → Settings) --

    public const int MinOverviewWindowHours = 1;
    public const int MaxOverviewWindowHours = 720;

    /// <summary>How far back the owner Overview counts recent errors, in hours.</summary>
    public int OverviewWindowHours { get; init; } = 24;

    public const int MinJobStallMinutes = 5;
    public const int MaxJobStallMinutes = 1440;

    /// <summary>A background job that says it is running or idle but has not reported for this long shows as Stalled on the Overview.</summary>
    public int JobStallMinutes { get; init; } = 30;

    // ---------------------------------------------------------------- lists and page weight (Admin → Settings) --

    public const int MinListPageSize = 5;
    public const int MaxListPageSize = 100;
    public const int MinSummaryCacheSeconds = 0;
    public const int MaxSummaryCacheSeconds = 3600;
    public const int MinSummaryTimeoutSeconds = 1;
    public const int MaxSummaryTimeoutSeconds = 120;
    public const int MinTrafficMaxWindowDays = 1;
    public const int MaxTrafficMaxWindowDays = 3650;
    public const int MinUsageCheckSeconds = 5;
    public const int MaxUsageCheckSeconds = 120;
    public const int MinVisitorFetchSeconds = 5;
    public const int MaxVisitorFetchSeconds = 75;
    public const int MinLiveWaitSeconds = 1;
    public const int MaxLiveWaitSeconds = 30;
    public const int MinVisitorLaneWorkers = 1;
    public const int MaxVisitorLaneWorkers = 8;
    public const int MinVisitorLaneCapacity = 10;
    public const int MaxVisitorLaneCapacity = 1000;
    public const int MinLivePollSeconds = 1;
    public const int MaxLivePollSeconds = 30;
    public const int MinLivePollMaxTries = 1;
    public const int MaxLivePollMaxTries = 120;
    public const int MinStatusPollPermitsPerMinute = 30;
    public const int MaxStatusPollPermitsPerMinute = 1200;
    public const int MinSuggestionPermitsPerMinute = 30;
    public const int MaxSuggestionPermitsPerMinute = 1200;
    public const int MinPwaNetworkTimeoutMs = 0;
    public const int MaxPwaNetworkTimeoutMs = 30_000;
    public const int MinPwaMaxStaticEntries = 20;
    public const int MaxPwaMaxStaticEntries = 500;
    public const int MinVisitorLanePerVisitor = 1;
    public const int MaxVisitorLanePerVisitor = 50;

    /// <summary>Rows per page on public lists before they split into pages.</summary>
    public int ListPageSize { get; init; } = 25;

    public const int MinRosterShowAllMax = 25;
    public const int MaxRosterShowAllMax = 500;

    /// <summary>An alliance page shows every member up to this many; a larger roster falls back to the pager.</summary>
    public int RosterShowAllMax { get; init; } = 150;

    /// <summary>Rows per page on admin lists.</summary>
    public int AdminListPageSize { get; init; } = 50;

    /// <summary>Whether the admin menu shows the "Find a page" box (<c>admin.menu.find</c>).</summary>
    public bool AdminMenuFind { get; init; } = true;

    /// <summary>Traffic, usage and crawler totals are reused for this many seconds instead of being recounted. 0 turns it off.</summary>
    public int SummaryCacheSeconds { get; init; } = 60;

    /// <summary>A heavy summary that runs longer than this many seconds is cancelled.</summary>
    public int SummaryTimeoutSeconds { get; init; } = 8;

    /// <summary>The widest date range the traffic summary will cover, in days.</summary>
    public int TrafficMaxWindowDays { get; init; } = 90;

    /// <summary>A background API key usage check that runs longer than this many seconds is cancelled and shown as failed.</summary>
    public int UsageCheckSeconds { get; init; } = 30;

    /// <summary>The most a visitor's page may spend fetching live data (the website read and every API attempt together) before it shows what it has.</summary>
    public int VisitorFetchSeconds { get; init; } = 20;

    /// <summary>The longest a visitor's page waits for game data it does not have yet, all the resources of the page together; after that it shows "still fetching" while the fetch carries on.</summary>
    public int LiveWaitSeconds { get; init; } = 6;

    /// <summary>How many visitor fetches may run side by side.</summary>
    public int VisitorLaneWorkers { get; init; } = 2;

    /// <summary>How many visitor fetches may be waiting or running at once; past it a page shows "busy" instead of queuing.</summary>
    public int VisitorLaneCapacity { get; init; } = 100;

    /// <summary>Seconds between a waiting page's checks on a fetch that is still running.</summary>
    public int LivePollSeconds { get; init; } = 2;

    /// <summary>How many checks a waiting page makes before it stops and offers "try again".</summary>
    public int LivePollMaxTries { get; init; } = 30;

    /// <summary>How many status checks one visitor's pages may make per minute (the fetching notice's polling).</summary>
    public int StatusPollPermitsPerMinute { get; init; } = 120;

    /// <summary>How many search and suggestion requests one visitor may make per minute (the search page, the spotlight and the players and alliances suggestions share it).</summary>
    public int SuggestionPermitsPerMinute { get; init; } = 120;

    /// <summary>Install support (S6-3): the manifest link and the service worker. Off, /sw.js serves a worker that removes itself and clears its caches.</summary>
    public bool PwaEnabled { get; init; } = true;

    /// <summary>0 shows the offline page only when the network fails; above 0 it also shows after this many ms of waiting on a page.</summary>
    public int PwaNetworkTimeoutMs { get; init; } = 0;

    /// <summary>The most static files (CSS, scripts, fonts, images) the service worker keeps at once.</summary>
    public int PwaMaxStaticEntries { get; init; } = 120;

    /// <summary>How many visitor fetches one visitor may have waiting or running at once; beyond it the visitor is told the data is not available right now, and other visitors are not affected.</summary>
    public int VisitorLanePerVisitor { get; init; } = 10;
    // ---------------------------------------------------------------- request deadlines (Admin → Settings) --

    public const int MinRequestDeadlinePublicSeconds = 3;
    public const int MaxRequestDeadlinePublicSeconds = 60;
    public const int MinRequestDeadlineAdminSeconds = 5;
    public const int MaxRequestDeadlineAdminSeconds = 120;
    public const int MinRequestDeadlineLongSeconds = 30;
    public const int MaxRequestDeadlineLongSeconds = 600;

    /// <summary>A visitor page or call that runs longer than this many seconds is answered with a 503.</summary>
    public int RequestDeadlinePublicSeconds { get; init; } = 10;

    /// <summary>The same for owner pages under /admin.</summary>
    public int RequestDeadlineAdminSeconds { get; init; } = 30;

    /// <summary>The same for slow owner actions: backup, imports, data reset.</summary>
    public int RequestDeadlineLongSeconds { get; init; } = 120;

    // ---------------------------------------------------------------- site-wide limits (Admin → Settings) --

    public const int MinGlobalPerIpPermitsPerMinute = 60;
    public const int MaxGlobalPerIpPermitsPerMinute = 6000;
    public const int MinImagePerIpPermitsPerMinute = 30;
    public const int MaxImagePerIpPermitsPerMinute = 2000;
    public const int MinImageQueueLimit = 100;
    public const int MaxImageQueueLimit = 20000;

    /// <summary>
    /// Pages and calls one address may make in a minute across the whole site. Static files, the health check and a
    /// signed-in owner are not counted. A refused request gets the 429 page.
    /// </summary>
    public int GlobalPerIpPermitsPerMinute { get; init; } = 600;

    /// <summary>Image requests (<c>/img/…</c>) one address may make in a minute.</summary>
    public int ImagePerIpPermitsPerMinute { get; init; } = 240;

    /// <summary>Images waiting to be saved. When the queue is full, new ones are skipped and fetched again later.</summary>
    public int ImageQueueLimit { get; init; } = 2000;

    public const int MinClaimRunWorkers = 1;
    public const int MaxClaimRunWorkers = 8;
    public const int MinClaimRunKeepDays = 1;
    public const int MaxClaimRunKeepDays = 90;
    public const int MinClaimPollSeconds = 1;
    public const int MaxClaimPollSeconds = 30;
    public const int MinClaimResultShownMinutes = 1;
    public const int MaxClaimResultShownMinutes = 120;

    /// <summary>Claim runs ("Claim all", "Redeem now") that may redeem codes side by side. The rest wait their turn.</summary>
    public int ClaimRunWorkers { get; init; } = 2;

    /// <summary>Finished claim runs are kept this many days, then deleted.</summary>
    public int ClaimRunKeepDays { get; init; } = 7;

    public const int MinHistoryCountsCacheSeconds = 0;
    public const int MaxHistoryCountsCacheSeconds = 3600;

    /// <summary>Seconds Admin → History keeps the row counts of the snapshot tables before counting again. 0 counts on every view.</summary>
    public int HistoryCountsCacheSeconds { get; init; } = 300;

    public const int MinListFoldRows = 1;
    public const int MaxListFoldRows = 200;

    /// <summary>A secondary list with more rows than this starts closed (a fold); a shorter one stays open. Every folded list reads it.</summary>
    public int ListFoldRows { get; init; } = 10;

    // ---------------------------------------------------------------- remembered kingdom (Admin → Settings) --

    /// <summary>Catalog key <c>nav.recall_enabled</c>: write and read the <c>kc_last</c> cookie that remembers the last kingdom and alliance viewed.</summary>
    public bool RecallEnabled { get; init; } = true;

    public const int MinRecallDays = 1;
    public const int MaxRecallDays = 400;

    /// <summary>Catalog key <c>nav.recall_days</c>: how long the <c>kc_last</c> cookie lives.</summary>
    public int RecallDays { get; init; } = 180;

    public const int MinKvkEntryLiveRows = 0;
    public const int MaxKvkEntryLiveRows = 30;

    /// <summary>Catalog key <c>nav.kvk_entry_live_rows</c>: pairings listed under "Live now" on the KvK page when no kingdom is known. 0 hides the list.</summary>
    public int KvkEntryLiveRows { get; init; } = 10;

    public const int MinWelcomeCodesShown = 0;
    public const int MaxWelcomeCodesShown = 10;

    /// <summary>Catalog key <c>home.welcome_codes_shown</c>: active gift codes on the Welcome first screen (shown when no kingdom is known). 0 hides the card.</summary>
    public int WelcomeCodesShown { get; init; } = 3;
    public const int MinCodesBadgeFreshHours = 1;
    public const int MaxCodesBadgeFreshHours = 168;
    /// <summary>Catalog key <c>nav.codes_badge</c>: a count badge on the Codes tab when fresh gift codes are listed.</summary>
    public bool CodesTabBadge { get; init; } = true;
    /// <summary>Catalog key <c>codes.badge_fresh_hours</c>: a listed code counts toward the Codes badge for this many hours after it was published.</summary>
    public int CodesBadgeFreshHours { get; init; } = 48;
    /// <summary>Catalog key <c>nav.language_button</c>: the header language button. Off: language is chosen on the Appearance page only.</summary>
    public bool LanguageButton { get; init; } = true;
    /// <summary>Catalog key <c>nav.subnav_strip</c>: the row of the active tab's pages under the header on phones.</summary>
    public bool SubnavStrip { get; init; } = true;
    /// <summary>Catalog key <c>nav.tabbar_search_button</c>: the round search button above the phone tab bar.</summary>
    public bool TabbarSearchButton { get; init; } = true;

    // ---------------------------------------------------------------- look and share cards (Admin → Settings) --

    /// <summary>The theme names a visitor can pick (the <c>data-theme</c> spelling). <c>auto</c> is not listed: it is always allowed.</summary>
    public static readonly IReadOnlyList<string> AllThemes = ["night", "day", "ember", "jade", "contrast"];

    /// <summary>The theme a visitor with no saved choice sees: <c>auto</c> or one of <see cref="EnabledThemes"/>.</summary>
    public string DefaultTheme { get; init; } = "auto";

    /// <summary>The themes visitors may choose between. At least one.</summary>
    public IReadOnlyList<string> EnabledThemes { get; init; } = ["night", "day", "ember", "jade", "contrast"];

    /// <summary>
    /// KvK stage names (any letter case) that mean the battle is on, so the mood turns to battle. Empty until the owner has seen the
    /// stage name in the data.
    /// </summary>
    public IReadOnlyList<string> KvkBattleStages { get; init; } = [];

    public const int MaxKvkBattleStages = 10;

    /// <summary>The longest one stage name may be.</summary>
    public const int MaxKvkBattleStageLength = 40;

    /// <summary>
    /// The longest the stage list may be as typed: every stage at its longest, each followed by a comma and a space. The Settings
    /// input's maxlength, so the browser never cuts a list the server accepts.
    /// </summary>
    public const int MaxKvkBattleStagesText = MaxKvkBattleStages * (MaxKvkBattleStageLength + 2);

    public const int MinGiftMoodHours = 1;
    public const int MaxGiftMoodHours = 168;

    /// <summary>Hours a gift code counts as fresh on the mood line.</summary>
    public int GiftMoodHours { get; init; } = 24;

    public const int MinMoodCacheSeconds = 10;
    public const int MaxMoodCacheSeconds = 3600;

    /// <summary>Seconds the home mood line is reused before it is worked out again.</summary>
    public int MoodCacheSeconds { get; init; } = 60;

    public const int MinShareCardCacheMb = 8;
    public const int MaxShareCardCacheMb = 1024;

    /// <summary>Megabytes of rendered share cards kept on disk.</summary>
    public int ShareCardCacheMb { get; init; } = 64;

    public const int MinShareCardMaxAgeHours = 1;
    public const int MaxShareCardMaxAgeHours = 720;

    /// <summary>Hours a rendered share card is kept before it is drawn again.</summary>
    public int ShareCardMaxAgeHours { get; init; } = 24;

    public const int MinShareCardRenderSlots = 1;
    public const int MaxShareCardRenderSlots = 8;

    /// <summary>Share cards drawn at the same time; more visitors wait for a free slot.</summary>
    public int ShareCardRenderSlots { get; init; } = 2;

    /// <summary>Seconds between the Home card's checks on a running claim.</summary>
    public int ClaimPollSeconds { get; init; } = 2;

    /// <summary>Minutes the Home card keeps showing the result of a finished claim.</summary>
    public int ClaimResultShownMinutes { get; init; } = 10;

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

    /// <summary>Due items last fetched before this many hours ago outrank never-attempted items. 0 disables this override.</summary>
    public int CrawlerPriorityAfterFetchHours { get; init; } = 336;

    /// <summary>Items due for this many hours outrank never-attempted items. 0 disables this override.</summary>
    public int CrawlerPriorityAfterOverdueHours { get; init; } = 168;

    public int CrawlerMaxCallsPerDay { get; init; } = 5000;
    public int CrawlerMaxCallsPerMinute { get; init; } = 60;
    public int CrawlerTickSeconds { get; init; } = 30;

    /// <summary>How many crawler calls run at once (1–16). Calls are spread over the keys; each key keeps its own
    /// per-minute and daily limits, and the crawler stays within its own per-minute and daily caps.</summary>
    public int CrawlerParallelism { get; init; } = 4;

    /// <summary>Kingdoms per page when the crawler reads the whole kingdom list ("every kingdom" scope). MightPulse
    /// refuses sizes it does not allow (at most 96); 24 is the size the site's own kingdom pages use.</summary>
    public int CrawlerKingdomPageSize { get; init; } = 24;

    /// <summary>How many alliances of each kingdom's alliance-power board are crawled (the board holds at most 100).</summary>
    public int CrawlerAlliancesPerKingdom { get; init; } = 100;

    /// <summary>Also keep each kingdom's top-players board (fetched separately only when the kingdom answer lacks it).</summary>
    public bool CrawlerTopPlayers { get; init; } = true;

    /// <summary>Also fetch full details (heroes, gear) of every alliance member, up to 50 per call. MightPulse bills one request per member.</summary>
    public bool CrawlerPlayerDetails { get; init; } = false;

    /// <summary>
    /// With <see cref="CrawlerPlayerDetails"/>: fetch each alliance with every member's full details in one call
    /// (include=members_full) instead of the roster plus lists of players. Used only while <c>quota.cost.alliancefull</c> says that call
    /// is billed as one request: billed per member it saves nothing and uses up the account's minute.
    /// </summary>
    public bool CrawlerAllianceMembersFull { get; init; } = true;

    /// <summary>
    /// With <see cref="CrawlerPlayerDetails"/>: also fetch players on the kingdom's player boards who are in no alliance
    /// (an alliance's roster never reaches them), up to 50 to a call.
    /// </summary>
    public bool CrawlerUnaffiliatedPlayers { get; init; } = true;

    /// <summary>
    /// Scale with configured account groups instead of fixed limits. Each group contributes a share of its minute
    /// allowance and its daily room above the visitors' reserve. The fixed limits apply only when this is off.
    /// </summary>
    public bool CrawlerAutoScale { get; init; } = true;

    /// <summary>Share of each account group's per-minute limit the crawler may use (the rest stays for visitors).</summary>
    public int CrawlerKeySharePercent { get; init; } = 80;

    /// <summary>Scaling with the keys: calls in flight per usable key (calls that wait for an update hold a slot meanwhile).</summary>
    public int CrawlerParallelPerKey { get; init; } = 6;

    /// <summary>
    /// Re-fetch every stored resource older than <see cref="CrawlerIntervalHours"/>, whoever first looked it up. Off by default:
    /// it spends calls on data nobody views; refresh on view covers what people actually open.
    /// </summary>
    public bool CrawlerRefreshStored { get; init; } = false;

    /// <summary>Base back-off after a failed or pending fetch; doubles per attempt, capped at the interval.</summary>
    public int CrawlerRetryMinutes { get; init; } = 15;

    /// <summary>
    /// Seconds the crawler lets MightPulse hold a player or alliance call while it updates an old copy (<c>wait</c>, 0–60),
    /// so the crawler stores the update instead of the old copy for the same one request. 0 turns it off.
    /// </summary>
    public int CrawlerWaitSeconds { get; init; } = 30;

    /// <summary>
    /// When MightPulse still answered with an old copy (the update outlasted the wait), fetch it again once after its
    /// <c>retry_after</c>, inside MightPulse's 10-minute free window, to store the update at no cost.
    /// </summary>
    public bool CrawlerFollowUp { get; init; } = true;

    // ---------------------------------------------------------------- search --

    public int SearchMinChars { get; init; } = 2;

    /// <summary>Most matches one search can reach, across all its pages.</summary>
    public int SearchMaxResults { get; init; } = 100;

    /// <summary>How many workers index stored copies at once when the owner rebuilds the search index (1–16).</summary>
    public int SearchRebuildWorkers { get; init; } = 4;

    /// <summary>Suggestions shown under a search field while the visitor types (from the stored search index, no API calls).</summary>
    public int SearchSuggestResults { get; init; } = 8;

    // ---------------------------------------------------------------- request log (Admin → Traffic) --

    public bool RequestLogEnabled { get; init; } = true;

    /// <summary>Days request-log rows are kept. 0 keeps them forever.</summary>
    public int RequestLogRetentionDays { get; init; } = 30;

    public bool RequestLogStaticFiles { get; init; } = true;
    public bool RequestLogBots { get; init; } = true;
    public bool RequestLogOwner { get; init; } = true;
    public bool RequestLogQueryStrings { get; init; } = true;

    public const int MinRouteLatencyRows = 5;
    public const int MaxRouteLatencyRows = 200;

    /// <summary>Most routes the "Slowest routes" fold on Admin → Traffic lists, slowest 95th percentile first.</summary>
    public int RouteLatencyRows { get; init; } = 25;

    public const int MinRouteLatencyMinSamples = 1;
    public const int MaxRouteLatencyMinSamples = 100000;

    /// <summary>Requests a route needs in the window before the "Slowest routes" fold lists it.</summary>
    public int RouteLatencyMinSamples { get; init; } = 20;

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

    // ---------------------------------------------------------------- data sources (Admin → API usage → Data sources) --

    /// <summary>Use the MightPulse API (keys and quota). Off: only stored copies and the website are used.</summary>
    public bool MightPulseApiEnabled { get; init; } = true;

    /// <summary>
    /// Read MightPulse's public website (the JSON its own pages load) before spending an API call. Free; a miss or a
    /// failure falls through to the API. Never paused automatically: every attempt and failure is in the API call log.
    /// </summary>
    public bool SiteSourceEnabled { get; init; } = true;

    /// <summary>The website read by <see cref="SiteSourceEnabled"/>.</summary>
    public string SiteSourceBaseUrl { get; init; } = "https://mightpulse.com";

    /// <summary>What is read from the website: "player", "alliance", "kvk_scores".</summary>
    public IReadOnlyList<string> SiteSourceKinds { get; init; } = ["player", "alliance", "kvk_scores"];

    /// <summary>Website requests per minute, for the whole site (a player lookup is two requests).</summary>
    public int SiteSourcePerMinute { get; init; } = 30;

    /// <summary>
    /// The longest a read waits for its turn under <see cref="SiteSourcePerMinute"/>; a longer queue sends that read to the
    /// API (logged as site_busy) so pages never hang behind a burst. The next read tries the website again.
    /// </summary>
    public int SiteSourceMaxWaitSeconds { get; init; } = 5;

    /// <summary>A Refresh (button, background or crawler) accepts a website copy at most this many minutes old; older goes to the API.</summary>
    public int SiteSourceMaxAgeMinutes { get; init; } = 60;

    /// <summary>How long one website request may take, in seconds.</summary>
    public int SiteSourceTimeoutSeconds { get; init; } = 20;

    /// <summary>Obey the website's robots.txt.</summary>
    public bool SiteSourceRespectRobots { get; init; } = true;

    // ---------------------------------------------------------------- website log (Admin → Website log) --

    /// <summary>Record every website request (address, user agent, status code, timing, headers, a body sample).</summary>
    public bool SiteRequestLogEnabled { get; init; } = true;

    /// <summary>Days website-request records are kept. 0 keeps them forever.</summary>
    public int SiteRequestLogRetentionDays { get; init; } = 30;

    /// <summary>How many characters of each response body are kept with its record. 0 keeps none.</summary>
    public int SiteRequestLogBodyChars { get; init; } = 2000;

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

    public const int MinSavedCopyMaxAgeDays = 1;
    public const int MaxSavedCopyMaxAgeDays = 365;

    /// <summary>When live data cannot run (limit used up, service paused or busy, too slow), show the newest saved copy marked as saved instead of an error.</summary>
    public bool SavedCopyFallback { get; init; } = true;

    /// <summary>The oldest saved copy shown in place of live data, in days. An older copy shows the error with its next step.</summary>
    public int SavedCopyMaxAgeDays { get; init; } = 30;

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
    /// Background player and alliance fetches accept a MightPulse-side copy up to this many minutes old (an older one makes
    /// MightPulse queue an update). Every call counts the same either way. The Refresh button always asks for
    /// <see cref="RefreshButtonMaxAgeSeconds"/>.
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

    /// <summary>Show the past (ended and expired) codes on the public page. On by default.</summary>
    public bool GiftCodesShowPast { get; init; } = true;

    /// <summary>
    /// Ask the game, every <see cref="GiftCodeExpiryCheckHours"/>, whether each listed code still works, by redeeming
    /// it for <see cref="GiftCodeExpiryCheckPlayer"/>; a dead code is marked expired. Uses the auto-redeem connections.
    /// </summary>
    public bool GiftCodeExpiryCheckEnabled { get; init; } = true;

    /// <summary>Hours between two expiry checks of the same code.</summary>
    public int GiftCodeExpiryCheckHours { get; init; } = 6;

    /// <summary>
    /// The registered auto-redeem ID the expiry check redeems codes for (it gets the rewards). Null uses the earliest
    /// registered ID that is not paused.
    /// </summary>
    public string? GiftCodeExpiryCheckPlayer { get; init; } = null;

    // ---------------------------------------------------------------- gift-code auto-redeem (Admin → Auto-redeem) --

    /// <summary>Redeem published codes for registered governor IDs. Nothing is sent until someone registers.</summary>
    public bool GiftRedeemEnabled { get; init; } = true;

    /// <summary>Redemption requests per minute to the game's service, per exit (direct connection or proxy); others report about 30 as its limit.</summary>
    public int GiftRedeemPerMinute { get; init; } = 30;

    /// <summary>Redemption calls in flight at the same time, across all exits (direct connection and proxies).</summary>
    public int GiftRedeemParallelCalls { get; init; } = 16;

    /// <summary>
    /// The longest rest, in minutes, for a connection that keeps failing. A failing connection rests the retry delay,
    /// doubling on each failure, up to this.
    /// </summary>
    public int GiftRedeemProxyMaxRestMinutes { get; init; } = 60;

    /// <summary>Retries of a failed redemption (timeouts, server errors) before it counts as failed.</summary>
    public int GiftRedeemMaxRetries { get; init; } = 3;

    /// <summary>Minutes before a failed redemption is retried, and how long runs pause after the service asks to slow down.</summary>
    public int GiftRedeemRetryDelayMinutes { get; init; } = 10;

    /// <summary>An ID is paused after this many "invalid ID" answers in a row.</summary>
    public int GiftRedeemPauseAfterInvalid { get; init; } = 3;

    /// <summary>Who may register a governor ID on the public form.</summary>
    public GiftRedeemAudience GiftRedeemWhoMayRegister { get; init; } = GiftRedeemAudience.Anyone;

    /// <summary>Alliance tags in the home kingdom counted as home alliances, besides <see cref="HomeAllianceTag"/>.</summary>
    public IReadOnlyList<string> GiftRedeemAllianceTags { get; init; } = [];

    /// <summary>Alliances ("kid/TAG") whose new members are registered automatically.</summary>
    public IReadOnlyList<string> GiftRedeemSyncAlliances { get; init; } = [];

    /// <summary>Hours between two roster syncs of <see cref="GiftRedeemSyncAlliances"/>.</summary>
    public int GiftRedeemSyncHours { get; init; } = 24;

    /// <summary>
    /// The owner has paused the scheduled roster sync (a switch for the one job that had none). Only the owner sets it, on the
    /// Auto-redeem settings or the Overview's Background jobs panel; the "Sync now" button still works while it is on.
    /// </summary>
    public bool RosterSyncPaused { get; init; } = false;

    /// <summary>
    /// What the roster sync does with a registered ID tagged with a synced alliance that is no longer on its roster. Only
    /// IDs the sync or the owner added are touched; self-registered IDs never are.
    /// </summary>
    public GiftRedeemLeaverAction GiftRedeemSyncLeavers { get; init; } = GiftRedeemLeaverAction.Pause;

    /// <summary>The game's gift-code redemption endpoint (the official page's backend).</summary>
    public string GiftRedeemEndpoint { get; init; } = "https://kingshot-giftcode.centurygame.com/api/gift_code";

    /// <summary>The signing value the official page's script ships publicly; changes only if the game changes its page.</summary>
    public string GiftRedeemSigningKey { get; init; } = "mN4!pQs6JrYwV9";

    /// <summary>
    /// Proxies for redemption calls, one per line (see <see cref="Features.GiftCodes.Redeem.RedeemProxy"/>), encrypted with the
    /// site's master key (<see cref="Secrets.SecretPurposes.GiftRedeemProxies"/>) because lines may carry passwords.
    /// </summary>
    public string? GiftRedeemProxiesProtected { get; init; } = null;

    /// <summary>Also redeem over the server's own connection besides the proxies. With no proxy it is always used.</summary>
    public bool GiftRedeemUseDirect { get; init; } = true;

    /// <summary>The address a proxy check asks through each proxy; any HTTP answer means the proxy works.</summary>
    public string GiftRedeemProxyCheckUrl { get; init; } = "https://kingshot-giftcode.centurygame.com/";

    /// <summary>Seconds a proxy check waits for an answer.</summary>
    public int GiftRedeemProxyCheckSeconds { get; init; } = 15;

    /// <summary>Proxy checks run at the same time (imports, check all, remove not working).</summary>
    public int GiftRedeemProxyCheckParallel { get; init; } = 25;

    /// <summary>The most proxies the list keeps. An import stops checking once the list is full.</summary>
    public int GiftRedeemProxyMax { get; init; } = 50;

    /// <summary>
    /// Addresses of proxy lists the import downloads (one list per address, read like a .txt or .csv file), such as
    /// ProxyScrape's free list. Kept from the last import so the owner can run it again.
    /// </summary>
    public IReadOnlyList<string> GiftRedeemProxySources { get; init; } = [];

    /// <summary>Seconds the import waits for each proxy list address to answer.</summary>
    public int GiftRedeemProxySourceSeconds { get; init; } = 30;

    /// <summary>The last check of each stored proxy (by id; no credentials).</summary>
    public IReadOnlyList<Features.GiftCodes.Redeem.GiftProxyCheck> GiftRedeemProxyChecks { get; init; } = [];

    // ---------------------------------------------------------------- reCAPTCHA (public registration form) --

    /// <summary>Ask for reCAPTCHA on the public ID registration form. Off until the owner adds keys.</summary>
    public bool RecaptchaEnabled { get; init; } = false;

    // ---------------------------------------------------------------- images (Admin → Stored data) --

    /// <summary>Hosts game images may be fetched from (a host also covers its subdomains). Images are stored in the
    /// database and served from our own /img/ links; anything from another host is not shown.</summary>
    public IReadOnlyList<string> ImageSourceHosts { get; init; } = ["api.mightpulse.com", "got-global-avatar.akamaized.net"];

    /// <summary>The largest image stored, in kilobytes.</summary>
    public int ImageMaxKilobytes { get; init; } = 2048;

    /// <summary>A stored image is fetched again when viewed after this many days. 0 keeps the first copy forever.</summary>
    public int ImageRefreshDays { get; init; } = 30;

    /// <summary>Which kind of reCAPTCHA key the owner has: the v2 "I'm not a robot" checkbox or the invisible v3 score.
    /// Google ties each key to one kind, and the wrong widget shows "Invalid key type".</summary>
    public RecaptchaKind RecaptchaKind { get; init; } = RecaptchaKind.Checkbox;

    public string? RecaptchaSiteKey { get; init; } = null;

    /// <summary>The secret key, encrypted with the site's master key (<see cref="Secrets.SecretPurposes.RecaptchaSecret"/>).</summary>
    public string? RecaptchaSecretProtected { get; init; } = null;

    /// <summary>The lowest score accepted when Google returns one (reCAPTCHA v3); v2 answers carry no score.</summary>
    public double RecaptchaMinScore { get; init; } = 0.5;

    // ---------------------------------------------------------------- event sign-ups (Admin → Events) --

    /// <summary>Who may sign up for events. Checked against the player's alliance; fail-open when MightPulse is down.</summary>
    public GiftRedeemAudience EventSignupWhoMay { get; init; } = GiftRedeemAudience.HomeAlliance;

    /// <summary>Alliance tags in the home kingdom counted as home alliances for sign-ups, besides <see cref="HomeAllianceTag"/>.</summary>
    public IReadOnlyList<string> EventAllianceTags { get; init; } = [];

    /// <summary>A repeat rule creates each event this many hours before it starts.</summary>
    public int EventCreateAheadHours { get; init; } = 72;

    /// <summary>"Starts soon" is raised this many minutes before an event starts.</summary>
    public int EventReminderMinutes { get; init; } = 30;

    /// <summary>How many days ahead the game calendar shows.</summary>
    public int EventCalendarDays { get; init; } = 7;

    /// <summary>The game's daily reset, "HH:mm" in UTC.</summary>
    public string GameDailyResetUtc { get; init; } = "00:00";

    /// <summary>Ask for reCAPTCHA on the public sign-up form (only when reCAPTCHA is on and has keys).</summary>
    public bool EventSignupRecaptcha { get; init; } = true;

    /// <summary>Owner text above the open events; null shows the built-in localized line.</summary>
    public string? EventSignupsIntro { get; init; } = null;

    /// <summary>Reliability shows next to a member once this many of their sign-ups have attendance marked.</summary>
    public int EventReliabilityMinEvents { get; init; } = 3;

    // ---------------------------------------------------------------- history (Admin → History) --

    /// <summary>The daily snapshot job tops up the history of the home alliance, watched entries and departed members.</summary>
    public bool SnapshotJobEnabled { get; init; } = true;

    /// <summary>The UTC hour from which the daily snapshot runs (after MightPulse's board refresh at about 01:00 UTC).</summary>
    public int SnapshotHourUtc { get; init; } = 2;

    /// <summary>Snapshot days older than this are deleted. 0 keeps history forever.</summary>
    public int SnapshotRetentionDays { get; init; } = 365;

    /// <summary>The daily snapshot also covers every account's linked governor ("Your player"), for its 7-day change.</summary>
    public bool SnapshotLinkedPlayers { get; init; } = true;

    /// <summary>Members who leave the home alliance or a watched alliance are still snapshotted for this many days.</summary>
    public int DepartedTrackDays { get; init; } = 30;

    /// <summary>A member whose power has not moved for this many days is listed as possibly inactive.</summary>
    public int InactiveDays { get; init; } = 7;

    /// <summary>How many days older than the window a change's baseline may be before the change shows as not available.</summary>
    public int HistoryBaselineToleranceDays { get; init; } = 3;

    /// <summary>
    /// The quiet-members review list needs this many days of snapshots per member, and calls a member quiet when nothing
    /// they show (power, kills, town centre) changed over that many days.
    /// </summary>
    public int QuietMembersDays { get; init; } = 7;

    /// <summary>
    /// The quiet-members list works for any alliance the site has history for (the crawler records every alliance it
    /// reads), and every alliance page links to it. Off: only the home alliance and watched alliances.
    /// </summary>
    public bool QuietMembersAnyAlliance { get; init; } = true;

    // ---------------------------------------------------------------- home (Admin → Settings → Home feed and claim) --

    /// <summary>Rows in the Home intel feed.</summary>
    public int HomeFeedItems { get; init; } = 6;

    /// <summary>The newest this many watchlist entries are checked for a notable weekly change.</summary>
    public int HomeFeedWatchScan { get; init; } = 10;

    /// <summary>A watched player or alliance appears in the feed when its 7-day power change is at least this many percent, up or down.</summary>
    public double HomeFeedMinChangePercent { get; init; } = 3;

    /// <summary>How long the watchlist and quiet-member feed rows are reused. 0 turns the cache off.</summary>
    public int HomeFeedCacheMinutes { get; init; } = 10;

    /// <summary>Claim on Home redeems at most this many codes per click.</summary>
    public int HomeClaimMaxCodes { get; init; } = 10;

    // ---------------------------------------------------------------- claims (Admin → Claims) --

    /// <summary>A player can claim a governor ID another account has linked, with a screenshot and an in-game code.</summary>
    public bool ClaimsEnabled { get; init; } = true;

    /// <summary>
    /// The owner's governor ID. Claimants send their claim code to it in an in-game mail, and anyone can message it for
    /// help with a claim. Null: claims cannot be filed (there is nowhere to send the code).
    /// </summary>
    public string? ClaimContactGovernorId { get; init; } = null;

    /// <summary>A claim screenshot may be at most this many kilobytes.</summary>
    public int ClaimScreenshotMaxKb { get; init; } = 4096;

    /// <summary>One account may have at most this many open claims.</summary>
    public int ClaimMaxOpenPerAccount { get; init; } = 2;

    /// <summary>A claim's screenshot is deleted this many days after the claim is decided (0: as soon as it is decided).</summary>
    public int ClaimScreenshotKeepDays { get; init; } = 30;

    /// <summary>An account that lost its player to an approved claim is told so on its account page for this many days.</summary>
    public int ClaimNoticeDays { get; init; } = 30;

    // ---------------------------------------------------------------- View as user (Admin → Users) --

    public const int MinViewAsMinutes = 5;
    public const int MaxViewAsMinutes = 120;
    public const int MinViewAsMaxStartsPerHour = 1;
    public const int MaxViewAsMaxStartsPerHour = 200;

    /// <summary>The owner may start a "view as user" session from Admin → Users. Off ends every open session at its next request.</summary>
    public bool ViewAsEnabled { get; init; } = true;

    /// <summary>Offer the full-access mode (the owner can act as the user). Off by default; read-only is always what is left.</summary>
    public bool ViewAsFullAccessEnabled { get; init; } = false;

    /// <summary>How long a "view as user" session lasts before it ends by itself.</summary>
    public int ViewAsMinutes { get; init; } = 15;

    /// <summary>Show the user "The site owner viewed your account on {date}" on their account page.</summary>
    public bool ViewAsNotifyUser { get; init; } = true;

    /// <summary>The most "view as user" sessions that may be started in one hour (the owner's own guard against a stolen session).</summary>
    public int ViewAsMaxStartsPerHour { get; init; } = 20;

    // ---------------------------------------------------------------- Me context (Admin → Users, "Me") --
    // Each property is a setting of the Q1 catalog; the dotted key it will carry there is in its summary (fix plan 0.4).

    public const int MinMeOfficerRank = 1;
    public const int MaxMeOfficerRank = 5;
    public const int MinMeStaleHours = 1;
    public const int MaxMeStaleHours = 720;
    public const int MinMeCacheSeconds = 0;
    public const int MaxMeCacheSeconds = 600;

    /// <summary>Catalog key <c>me.officer_min_rank</c>: the lowest alliance role (1 to 5) that counts as officer. Default 4.</summary>
    public int MeOfficerMinRank { get; init; } = 4;

    /// <summary>
    /// Catalog key <c>me.officer_methods</c>: verification methods (claim, rename-code, screenshot, owner; comma separated) strong
    /// enough for officer gates. A screenshot can be edited, so it is left out by default.
    /// </summary>
    public string MeOfficerMethods { get; init; } = "claim,rename-code,owner";

    /// <summary>Catalog key <c>me.rank_map</c>: raw API rank number to role, e.g. <c>9=R5,8=R4</c>. Empty by default; the escape hatch if the API's numbering differs.</summary>
    public string MeRankMap { get; init; } = "";

    /// <summary>Catalog key <c>me.stale_hours</c>: a stored player copy older than this marks the Me context as stale. Default 72.</summary>
    public int MeStaleHours { get; init; } = 72;

    /// <summary>Catalog key <c>me.cache_seconds</c>: how long a user's Me snapshot is kept in memory (0 turns it off). Default 60.</summary>
    public int MeCacheSeconds { get; init; } = 60;

    // ---------------------------------------------------------------- Sensitive data (shield, burn; Admin → Users, "Me") --

    public const int MinSensitiveShieldMaxAgeMinutes = 1;
    public const int MaxSensitiveShieldMaxAgeMinutes = 1440;
    public const int MinSensitiveMaxFutureDays = 1;
    public const int MaxSensitiveMaxFutureDays = 365;

    /// <summary>Catalog key <c>sensitive.shield_max_age_minutes</c>: a stored copy older than this shows shield status as "may have changed". Default 60.</summary>
    public int SensitiveShieldMaxAgeMinutes { get; init; } = 60;

    /// <summary>Catalog key <c>sensitive.max_future_days</c>: a shield or burn end time further ahead than this is ignored as bad data. Default 30.</summary>
    public int SensitiveMaxFutureDays { get; init; } = 30;

    /// <summary>Catalog key <c>me.default_time_zone</c>: the IANA time zone for users who have none. Default UTC.</summary>
    public string MeDefaultTimeZone { get; init; } = "UTC";

    /// <summary>Catalog key <c>me.device_hint.enabled</c>: remember a governor ID on the device for prefill. Off removes the script's work and the key.</summary>
    public bool MeDeviceHintEnabled { get; init; } = true;

    /// <summary>Catalog key <c>me.sweep.enabled</c>: the hourly verification safety sweep.</summary>
    public bool MeSweepEnabled { get; init; } = true;

    // ---------------------------------------------------------------- Email sign-in (Admin → Users) --

    public const int MinPasswordMinLength = 8;
    public const int MaxPasswordMinLength = 64;
    public const int MinPasswordLockoutAttempts = 3;
    public const int MaxPasswordLockoutAttempts = 20;
    public const int MinPasswordLockoutMinutes = 1;
    public const int MaxPasswordLockoutMinutes = 1440;
    public const int MinSetPasswordLinkHours = 1;
    public const int MaxSetPasswordLinkHours = 168;

    /// <summary>Email and password appears on the sign-in page and works. Off by default: the owner switches it on when ready.</summary>
    public bool PasswordSigninEnabled { get; init; } = false;

    /// <summary>Anyone may create an account with an email and a password. Off by default: the email cannot be verified until email sending exists.</summary>
    public bool PasswordSignupEnabled { get; init; } = false;

    /// <summary>The shortest password accepted.</summary>
    public int PasswordMinLength { get; init; } = 12;

    /// <summary>Wrong passwords within the lockout window that lock the account.</summary>
    public int PasswordLockoutAttempts { get; init; } = 5;

    /// <summary>The window the wrong passwords are counted in, and how long the account stays locked.</summary>
    public int PasswordLockoutMinutes { get; init; } = 15;

    /// <summary>How long a set-password link lives.</summary>
    public int SetPasswordLinkHours { get; init; } = 24;

    // ---------------------------------------------------------------- Bear Hunt (Admin → Bear Hunt) --

    /// <summary>The Bear Hunt views look at this many of the latest hunts.</summary>
    public int BearHuntRecentHunts { get; init; } = 10;

    /// <summary>How many top contributors the Bear Hunt page lists.</summary>
    public int BearHuntTopCount { get; init; } = 10;

    /// <summary>A player is judged (unreliable, promotion) only after this many counted hunts.</summary>
    public int BearHuntMinHunts { get; init; } = 3;

    /// <summary>Rows 1 to this number count as the front row.</summary>
    public int BearHuntFrontRows { get; init; } = 1;

    /// <summary>A front-row player whose attendance is below this percentage is listed as unreliable.</summary>
    public int BearHuntUnreliableBelowPercent { get; init; } = 75;

    /// <summary>Promotion candidates attend at least this percentage of hunts.</summary>
    public int BearHuntPromotionAttendancePercent { get; init; } = 90;

    /// <summary>Promotion candidates' later-half average damage beats their earlier half by at least this percentage.</summary>
    public int BearHuntPromotionGrowthPercent { get; init; } = 10;

    /// <summary>An import may hold at most this many rows.</summary>
    public int BearHuntImportMaxRows { get; init; } = 500;

    /// <summary>An imported file may be at most this many kilobytes.</summary>
    public int BearHuntImportMaxKb { get; init; } = 1024;

    /// <summary>Owner text at the top of the public Bear Hunt page; null shows the built-in localized line.</summary>
    public string? BearHuntIntro { get; init; }

    // ---------------------------------------------------------------- opt-out (Admin → Removals) --

    /// <summary>Catalog key <c>privacy.auto_accept_verified</c>: a verified holder's own opt-out is accepted at once.</summary>
    public bool PrivacyAutoAcceptVerified { get; init; } = true;

    /// <summary>Catalog key <c>privacy.auto_accept_methods</c>: the verification methods that may opt out at once (a screenshot can be forged, and this path deletes data).</summary>
    public IReadOnlyList<string> PrivacyAutoAcceptMethods { get; init; } = ["claim", "rename-code", "owner"];

    /// <summary>Catalog key <c>privacy.surface.board</c>: <c>mask</c> keeps an opted-out player's row as "Hidden player"; <c>drop</c> removes it.</summary>
    public string PrivacySurfaceBoard { get; init; } = "mask";

    /// <summary>Catalog key <c>privacy.surface.roster</c>: as <see cref="PrivacySurfaceBoard"/>, for alliance rosters.</summary>
    public string PrivacySurfaceRoster { get; init; } = "mask";
}

/// <summary>reCAPTCHA key kinds: <see cref="Checkbox"/> is v2 "I'm not a robot"; <see cref="Score"/> is v3 (invisible, scored).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RecaptchaKind>))]
public enum RecaptchaKind
{
    Checkbox,
    Score,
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

[JsonConverter(typeof(JsonStringEnumConverter<GiftRedeemLeaverAction>))]
public enum GiftRedeemLeaverAction
{
    /// <summary>Keep redeeming for them.</summary>
    Keep,

    /// <summary>Pause the ID; the sync resumes it if the player is back on the roster.</summary>
    Pause,

    /// <summary>Remove the ID and its results.</summary>
    Remove,
}

[JsonConverter(typeof(JsonStringEnumConverter<GiftRedeemAudience>))]
public enum GiftRedeemAudience
{
    /// <summary>Any valid governor ID.</summary>
    Anyone,

    /// <summary>Players of the home kingdom.</summary>
    HomeKingdom,

    /// <summary>Members of the home alliance(s) in the home kingdom.</summary>
    HomeAlliance,
}
