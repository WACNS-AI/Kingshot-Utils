using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>The cost kinds of §6.3: the resource-key prefixes <c>api_calls.kind</c> stores, with the default way each is billed.</summary>
public static class QuotaKinds
{
    public static readonly IReadOnlyList<(string Kind, string DefaultMode)> All =
    [
        ("player", CostMode.PerCall),
        ("players", CostMode.PerId), // API docs, 2026-12-30: one request per ID
        ("alliance", CostMode.PerCall),
        ("alliancefull", CostMode.PerMember), // API docs, 2026-12-30: one per member and the rest of the minute (a check on 2026-11-16 saw one per call)
        ("kingdom", CostMode.PerCall),
        ("kingdoms", CostMode.PerCall),
        ("ranks", CostMode.PerCall),
        ("events", CostMode.PerCall),
        ("kvk", CostMode.PerCall),
        ("kvkscores", CostMode.PerCall),
        ("kvkmatchups", CostMode.PerCall),
        ("kvkranks", CostMode.PerCall), // S5-e adds the resource
        ("eventscores", CostMode.PerCall), // Q2
        ("outposts", CostMode.PerCall), // Q2
        ("transfers", CostMode.PerCall),
        ("transfergroup", CostMode.PerCall),
        ("kingdomtransfers", CostMode.PerCall),
    ];

    public static bool IsKnown(string kind) => All.Any(k => k.Kind == kind);

    /// <summary>The website source's own kind names differ from the resource prefixes for one kind (<c>kvk_scores</c> is <c>kvkscores</c>).</summary>
    public static string SiteName(string kind) => kind == "kvkscores" ? "kvk_scores" : kind;

    /// <summary>The call a kind stands for, as shown in the plan table.</summary>
    public static string Endpoint(string kind) =>
        kind switch
        {
            "player" => "GET /players/{id}",
            "players" => "GET /players?ids=",
            "alliance" => "GET /alliances/{kid}/{tag}",
            "alliancefull" => "GET /alliances/{kid}/{tag}?include=info,members_full",
            "kingdom" => "GET /kingdoms/{kid}",
            "kingdoms" => "GET /kingdoms",
            "ranks" => "GET /kingdoms/{kid}/ranks",
            "events" => "GET /kingdoms/{kid}/events",
            "kvk" => "GET /kingdoms/{kid}/kvk",
            "kvkscores" => "GET /kingdoms/{kid}/kvk/scores",
            "kvkmatchups" => "GET /kvk/matchups",
            "kvkranks" => "GET /kingdoms/{kid}/kvk/ranks",
            "eventscores" => "GET /players/{id}/event-scores",
            "outposts" => "GET /kingdoms/{kid}/outposts",
            "transfers" => "GET /transfers",
            "transfergroup" => "GET /transfers/{month}/groups/{n}",
            "kingdomtransfers" => "GET /kingdoms/{kid}/transfers/{month}",
            _ => "GET /" + kind,
        };
}

/// <summary>The quota planner's settings (group "quota"; the page is Admin, Data sources, Quota planner).</summary>
public static class QuotaSettings
{
    public const string Group = "quota";

    public static readonly SettingKey<int> WarnPercent = new("quota.warn_percent");
    public static readonly SettingKey<int> HeadroomPercent = new("quota.headroom_percent");
    public static readonly SettingKey<int> BurstSharePercent = new("quota.burst_share_percent");
    public static readonly SettingKey<int> VisitorFloor = new("quota.visitor_floor");
    public static readonly SettingKey<int> BackgroundListMinutePercent = new("quota.background_list_minute_percent");
    public static readonly SettingKey<bool> UseObservedCost = new("quota.use_observed_cost");
    public static readonly SettingKey<int> ObservedMinCalls = new("quota.observed_min_calls");
    public static readonly SettingKey<int> AssumeSiteHitPercent = new("quota.assume_site_hit_percent");
    public static readonly SettingKey<int> FactsCacheMinutes = new("quota.facts_cache_minutes");
    public static readonly SettingKey<int> PlanKeepDays = new("quota.plan_keep_days");
    public static readonly SettingKey<decimal> DataSourceCostAmount = new("quota.data_source_cost_amount");
    public static readonly SettingKey<string> DataSourceCostCurrency = new("quota.data_source_cost_currency");
    public static readonly SettingKey<int> CostDaysPerMonth = new("quota.cost_days_per_month");

    /// <summary>
    /// How much of an account's minute lists of players fetched in the background may fill, so visitors are not locked out. The
    /// auto-scaled crawler has its own, lower share, which leaves these lists something to work with.
    /// </summary>
    public const int DefaultBackgroundListMinutePercent = 90;

    public static SettingKey<string> Cost(string kind) => new("quota.cost." + kind);

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions()
    {
        yield return Int(WarnPercent.Key, 70, 10, 100, "WarnPercent", "%");
        yield return Int(HeadroomPercent.Key, 85, 10, 100, "HeadroomPercent", "%");
        yield return Int(BurstSharePercent.Key, 50, 5, 100, "BurstSharePercent", "%");
        yield return Int(VisitorFloor.Key, 500, 0, 1_000_000, "VisitorFloor", null);
        yield return Int(BackgroundListMinutePercent.Key, DefaultBackgroundListMinutePercent, 10, 100, "BackgroundListMinutePercent", "%");
        yield return new SettingDef(UseObservedCost.Key, SettingType.Bool, true, Group, "Settings.Quota.UseObservedCost.Label", "Settings.Quota.UseObservedCost.Help");
        yield return Int(ObservedMinCalls.Key, 20, 1, 1000, "ObservedMinCalls", null);
        yield return Int(AssumeSiteHitPercent.Key, 0, 0, 100, "AssumeSiteHitPercent", "%");
        foreach (var (kind, mode) in QuotaKinds.All)
            yield return new SettingDef(
                Cost(kind).Key,
                SettingType.Enum,
                mode,
                Group,
                "Settings.Quota.Cost." + kind + ".Label",
                "Settings.Quota.Cost.Help",
                Allowed: CostMode.All
            );
        yield return Int(FactsCacheMinutes.Key, 5, 0, 60, "FactsCacheMinutes", "min");
        yield return Int(PlanKeepDays.Key, 180, 14, 730, "PlanKeepDays", "days");
        yield return new SettingDef(
            DataSourceCostAmount.Key,
            SettingType.Decimal,
            0m,
            Group,
            "Settings.Quota.DataSourceCostAmount.Label",
            "Settings.Quota.DataSourceCostAmount.Help",
            Min: 0,
            Max: 1_000_000
        );
        yield return new SettingDef(
            DataSourceCostCurrency.Key,
            SettingType.Text,
            "USD",
            Group,
            "Settings.Quota.DataSourceCostCurrency.Label",
            "Settings.Quota.DataSourceCostCurrency.Help",
            Min: 3,
            Max: 3,
            Validate: ValidCurrency
        );
        yield return Int(CostDaysPerMonth.Key, 30, 1, 31, "CostDaysPerMonth", "days");
    }

    /// <summary>A currency code is three Latin letters (ISO 4217 style, for example USD).</summary>
    private static string? ValidCurrency(object value) =>
        value is string s && s.Length == 3 && s.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) ? null : "Settings.Quota.DataSourceCurrency.Invalid";

    private static SettingDef Int(string key, int def, int min, int max, string name, string? unit) =>
        new(key, SettingType.Int, def, Group, $"Settings.Quota.{name}.Label", $"Settings.Quota.{name}.Help", Min: min, Max: max, Unit: unit);
}
