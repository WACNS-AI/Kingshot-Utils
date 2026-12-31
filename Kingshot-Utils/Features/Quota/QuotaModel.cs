using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>How a line is billed: spends daily quota, is free (stored copies only), or is a free follow-up to an earlier call.</summary>
public enum CostClass
{
    Charged,
    Free,
    FreeFollowUp,
}

/// <summary>A KvK prep day is the peak: several jobs speed up on it. Every consumer is estimated for both.</summary>
public enum QuotaScenario
{
    NormalDay,
    KvkPrepDay,
}

/// <summary>How many calls of daily quota one request counts as (<c>quota.cost.&lt;kind&gt;</c>).</summary>
public static class CostMode
{
    public const string PerCall = "PerCall";
    public const string PerId = "PerId";
    public const string PerMember = "PerMember";

    public static readonly IReadOnlyList<string> All = [PerCall, PerId, PerMember];
}

/// <summary>
/// One kind of call a feature makes. <see cref="CostKind"/> is the resource-key prefix exactly as <c>api_calls.kind</c> stores it, so observed
/// costs join without a mapping table. <see cref="UnitsPerCall"/> is what one request carries (ids in a batch, members in an alliance): the
/// multiplier when the kind's cost mode is <c>PerId</c> or <c>PerMember</c>. <see cref="FillsRemaining"/> marks a line that takes whatever room
/// is left in its lane (the auto-scaled crawler): the planner clips it to that room instead of adding it on top.
/// </summary>
public sealed record QuotaLine(
    string Endpoint,
    string Parameters,
    string Frequency,
    double CallsPerDay,
    CostClass Cost,
    int BurstCalls,
    bool MightyOnly,
    string CostKind,
    double UnitsPerCall = 1,
    bool FillsRemaining = false,
    IReadOnlyList<string>? FrequencyArgs = null,
    bool ApiOnly = false
);

/// <summary>The settings as the planner sees them: a snapshot (no I/O), with pending changes laid over it when a switch is being checked.</summary>
public interface ISettingsView
{
    T Get<T>(SettingKey<T> key);
}

/// <summary>The planner's reading of <c>api_calls</c> for one kind over the last days.</summary>
public sealed record ObservedCost(long Calls, double CostFactor, double? SiteHitRatio, long SiteSample, double AvgPerDay, long MaxPerDay);

/// <summary>One day, source and kind of observed calls (the planner's per-consumer "observed" figures come from these).</summary>
public sealed record ObservedSourceKind(string Source, string Kind, double AvgPerDay, long Total);

/// <summary>Everything a consumer may need to estimate itself, loaded once and cached for <c>quota.facts_cache_minutes</c>.</summary>
public sealed record QuotaFacts(
    int HomeAllianceMembers,
    int WatchedAlliances,
    int WatchedPlayers,
    int LinkedPlayers,
    int DepartedTracked,
    int CrawlerKingdoms,
    int TargetsTotal,
    int ActiveKeys,
    int MightyKeys,
    int PerMinuteCapacity,
    int DailyCapacity,
    int BackgroundDailyCapacity,
    int MightyBackgroundDailyCapacity,
    double KvkPrepDayMinutes,
    IReadOnlyDictionary<string, ObservedCost> Observed
)
{
    /// <summary>Average visitor and refresh-button spend a day over the last days, in quota units (requests times each kind's observed cost).</summary>
    public double VisitorCallsPerDay { get; init; }

    /// <summary>Average calls a day by source and kind over the last days.</summary>
    public IReadOnlyList<ObservedSourceKind> BySourceKind { get; init; } = [];

    /// <summary>When the key limits were last read; null when no check has finished.</summary>
    public DateTimeOffset? CapacityCheckedUtc { get; init; }

    /// <summary>The latest limits check failed (the capacity shown is the last good one).</summary>
    public bool CapacityCheckFailed { get; init; }

    /// <summary>A limits check is running now.</summary>
    public bool CapacityChecking { get; init; }

    /// <summary>Distinct players, alliances and kingdoms members track in My targets (Featured entries not counted): the daily job refreshes them up to the caps.</summary>
    public int TargetPlayers { get; init; }

    public int TargetAlliances { get; init; }

    public int TargetKingdoms { get; init; }

    /// <summary>The number of groups of the newest stored transfer; 0 when none is stored (or there is no table for it yet).</summary>
    public int TransferGroups { get; init; }

    /// <summary>Days in which the observations were taken.</summary>
    public int ObservedDays { get; init; } = 7;

    public static QuotaFacts Empty { get; } =
        new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1440, new Dictionary<string, ObservedCost>());

    /// <summary>The average calls a day of one source (and optionally kinds) over the observed days.</summary>
    public double AvgPerDay(IReadOnlyCollection<string> sources, IReadOnlyCollection<string>? kinds = null) =>
        BySourceKind.Where(r => sources.Contains(r.Source) && (kinds is null || kinds.Count == 0 || kinds.Contains(r.Kind))).Sum(r => r.AvgPerDay);
}

public sealed record QuotaContext(SiteSettings Site, ISettingsView Settings, QuotaFacts Facts, QuotaScenario Scenario);

/// <summary>
/// One per feature that makes MightPulse calls, implemented in the feature's own folder and found by the planner through DI. A feature that
/// adds a call must ship one: free reads (stored copies only) declare lines with <c>CallsPerDay = 0</c> and <c>Cost = Free</c> so they show
/// in the table. <see cref="Estimate"/> is pure (no I/O) and is called once per scenario.
/// </summary>
public interface IQuotaConsumer
{
    /// <summary>The consumer id, for example <c>kvk.live-ranks</c>: unique among consumers, at most 60 characters (<c>quota_plan_days.consumer_key</c>).</summary>
    string FeatureKey { get; }

    /// <summary>Resource key of the feature's name (English and Arabic).</summary>
    string LabelKey { get; }

    /// <summary>The switch the owner flips: a catalog key, or <c>site.&lt;Property&gt;</c> for a legacy <see cref="SiteSettings"/> switch. Empty: always on.</summary>
    string EnabledSettingKey { get; }

    /// <summary><see cref="ApiCallSource"/> values its calls run under; observed calls are read from them.</summary>
    IReadOnlyList<string> SourceTags { get; }

    IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx);

    /// <summary>The calls run under a budget of their own (the crawler), not the shared background budget. Its tag is then not in <see cref="Kingshot_Utils.MightPulse.ApiCallSource.Background"/>.</summary>
    bool OwnBudget => false;

    /// <summary>Shown in the table but not added up: its calls are already part of another lane (the visitors' observed calls).</summary>
    bool Informational => false;
}

public enum QuotaVerdict
{
    Unknown,
    Fits,
    Tight,
    Over,
}

/// <summary>A reason the verdict is worse than the totals alone: a resource key with its arguments.</summary>
public sealed record QuotaFinding(string Key, IReadOnlyList<string> Args, QuotaVerdict Level, string? FeatureKey = null);

/// <summary>One line as the plan counts it: the factor applied, where it came from, the website discount and the calls charged.</summary>
public sealed record QuotaLineCost(QuotaLine Line, double Factor, string FactorSource, string AssumedMode, double SiteHit, double Charged, bool Clipped, double Requests = 0);

public sealed record QuotaScenarioLines(QuotaScenario Scenario, IReadOnlyList<QuotaLineCost> Lines, double Charged);

public sealed record QuotaConsumerPlan(
    IQuotaConsumer Consumer,
    bool Enabled,
    bool EnabledNow,
    QuotaScenarioLines Normal,
    QuotaScenarioLines KvkPrep,
    double? ObservedPerDay,
    string Lane
)
{
    public QuotaScenarioLines For(QuotaScenario s) => s == QuotaScenario.NormalDay ? Normal : KvkPrep;
}

public sealed record QuotaTotals(
    QuotaScenario Scenario,
    double Visitors,
    double Background,
    double BackgroundPlanned,
    bool BackgroundCapped,
    double OwnBudget,
    double Other,
    double Planned,
    long Capacity,
    double? Percent,
    QuotaVerdict Verdict,
    IReadOnlyList<QuotaFinding> Findings
);

/// <summary>
/// What the MightPulse data source costs, as typed in admin (<c>quota.data_source_cost_*</c>), with the day's cost and the cost of one call of
/// daily quota. <see cref="PerCall"/> is null when the daily capacity is not known yet.
/// </summary>
public sealed record DataSourceCost(decimal Monthly, string Currency, int DaysPerMonth, decimal PerDay, decimal? PerCall, long DailyCapacity);

public sealed record QuotaPlan(
    QuotaFacts Facts,
    IReadOnlyList<QuotaConsumerPlan> Consumers,
    QuotaTotals Normal,
    QuotaTotals KvkPrep,
    double WarnPercent,
    double HeadroomPercent,
    bool ApiEnabled,
    bool WhatIf,
    DataSourceCost? DataSource = null
)
{
    public QuotaTotals Worst => KvkPrep.Verdict > Normal.Verdict || (KvkPrep.Verdict == Normal.Verdict && (KvkPrep.Percent ?? 0) > (Normal.Percent ?? 0)) ? KvkPrep : Normal;

    public QuotaTotals For(QuotaScenario s) => s == QuotaScenario.NormalDay ? Normal : KvkPrep;
}

/// <summary>Changes laid over the stored settings for one plan: how a switch-on check shows "the plan after" without saving anything.</summary>
public sealed record QuotaPlanOverrides(SiteSettings? Site = null, IReadOnlyDictionary<string, object>? Settings = null);

public interface IQuotaPlanner
{
    Task<QuotaPlan> BuildAsync(IReadOnlyDictionary<string, bool>? whatIf, CancellationToken ct);

    /// <summary>The same, with pending settings laid over the stored ones (the switch-on check, S2-6b). Nothing is saved.</summary>
    Task<QuotaPlan> BuildAsync(IReadOnlyDictionary<string, bool>? whatIf, QuotaPlanOverrides? pending, CancellationToken ct);
}
