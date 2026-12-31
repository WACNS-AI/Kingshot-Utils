using Kingshot_Utils.Crawler;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>The crawler and search settings as typed. <see cref="Kingdoms"/> is a list of kingdom ids, comma or space separated.</summary>
public sealed class CrawlerForm
{
    public bool Enabled { get; set; }
    public string? Scope { get; set; }
    public string? Kingdoms { get; set; }
    public int? IntervalHours { get; set; }
    public int? PriorityAfterFetchHours { get; set; }
    public int? PriorityAfterOverdueHours { get; set; }
    public int? MaxCallsPerDay { get; set; }
    public int? MaxCallsPerMinute { get; set; }
    public int? TickSeconds { get; set; }
    public int? AlliancesPerKingdom { get; set; }
    public int? KingdomPageSize { get; set; }
    public int? Parallelism { get; set; }
    public int? VisitorReserve { get; set; }
    public bool TopPlayers { get; set; }
    public bool PlayerDetails { get; set; }
    public bool MembersFull { get; set; }
    public bool Unaffiliated { get; set; }
    public bool AutoScale { get; set; }
    public int? KeySharePercent { get; set; }
    public int? ParallelPerKey { get; set; }
    public bool RefreshStored { get; set; }
    public int? RetryMinutes { get; set; }
    public int? WaitSeconds { get; set; }
    public bool FollowUp { get; set; }
    public int? SearchMinChars { get; set; }
    public int? SearchSuggestResults { get; set; }
    public int? SearchMaxResults { get; set; }
    public int? SearchRebuildWorkers { get; set; }

    /// <summary>Error code → (min, max) for every number on the form: the check in the controller and the field's range and
    /// message on the page read the same limits.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        ["Interval"] = (1, 720),
        ["PriorityAfterFetch"] = (0, 8760),
        ["PriorityAfterOverdue"] = (0, 8760),
        ["PerDay"] = (0, 1_000_000),
        ["PerMinute"] = (1, 1000),
        ["Tick"] = (5, 3600),
        ["Alliances"] = (0, 100),
        ["PageSize"] = (1, KingdomsPageResource.MaxSize),
        ["Parallelism"] = (1, CrawlerJob.MaxParallelism),
        ["Reserve"] = (0, 1_000_000),
        ["Retry"] = (1, 1440),
        ["KeyShare"] = (1, 100),
        ["PerKey"] = (1, CrawlerJob.MaxParallelism),
        ["Wait"] = (0, MightPulseHttpClient.MaxWaitSeconds),
        ["MinChars"] = (1, 20),
        ["SuggestResults"] = (1, 20),
        ["Workers"] = (SearchRebuildJob.MinWorkers, SearchRebuildJob.MaxWorkers),
        ["MaxResults"] = (5, 200),
    };

    public static bool Fits(string code, int? value) => value is { } v && v >= Ranges[code].Min && v <= Ranges[code].Max;

    public static CrawlerForm From(SiteSettings s) =>
        new()
        {
            Enabled = s.CrawlerEnabled,
            Scope = s.CrawlerScope.ToString(),
            Kingdoms = string.Join(", ", s.CrawlerKingdoms),
            IntervalHours = s.CrawlerIntervalHours,
            PriorityAfterFetchHours = s.CrawlerPriorityAfterFetchHours,
            PriorityAfterOverdueHours = s.CrawlerPriorityAfterOverdueHours,
            MaxCallsPerDay = s.CrawlerMaxCallsPerDay,
            MaxCallsPerMinute = s.CrawlerMaxCallsPerMinute,
            TickSeconds = s.CrawlerTickSeconds,
            AlliancesPerKingdom = s.CrawlerAlliancesPerKingdom,
            KingdomPageSize = s.CrawlerKingdomPageSize,
            Parallelism = s.CrawlerParallelism,
            VisitorReserve = s.InteractiveDailyReserve,
            TopPlayers = s.CrawlerTopPlayers,
            PlayerDetails = s.CrawlerPlayerDetails,
            MembersFull = s.CrawlerAllianceMembersFull,
            Unaffiliated = s.CrawlerUnaffiliatedPlayers,
            AutoScale = s.CrawlerAutoScale,
            KeySharePercent = s.CrawlerKeySharePercent,
            ParallelPerKey = s.CrawlerParallelPerKey,
            RefreshStored = s.CrawlerRefreshStored,
            RetryMinutes = s.CrawlerRetryMinutes,
            WaitSeconds = s.CrawlerWaitSeconds,
            FollowUp = s.CrawlerFollowUp,
            SearchMinChars = s.SearchMinChars,
            SearchSuggestResults = s.SearchSuggestResults,
            SearchMaxResults = s.SearchMaxResults,
            SearchRebuildWorkers = s.SearchRebuildWorkers,
        };
}
