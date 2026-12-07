using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Features.Advisor;

internal enum AdvisorBuilding { TownCenter, Embassy, Barracks, Range, Stable, Academy }

/// <summary>A cost row. A resource the table does not hold is null (unknown), never zero: a free upgrade is stored as an explicit 0.</summary>
internal sealed record AdvisorUpgradeRule(long? Bread, long? Wood, long? Stone, long? Iron, int BaseSeconds)
{
    /// <summary>True when all four resources are known, so a gap can be worked out.</summary>
    internal bool IsComplete => Bread is not null && Wood is not null && Stone is not null && Iron is not null;
}

/// <summary>One KvK prep day: the activity that scores and the resource key of its advice sentence.</summary>
internal sealed record AdvisorKvkDay(int Day, AdvisorActivity Activity, string AdviceKey, string? ThemeNameKey);

/// <summary>
/// The game figures the Advisor plans with, read once per request from the game-data tables (<c>building-costs</c>,
/// <c>town-center-prerequisites</c>, <c>kvk-prep-days</c>). A figure the tables lack is null, never a guess: the page then says
/// there is no cost data for that level.
/// </summary>
internal sealed class AdvisorGameData
{
    private readonly Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule> _costs;
    private readonly Dictionary<int, AdvisorBuilding> _prerequisites;
    private readonly IReadOnlyDictionary<int, AdvisorKvkDay> _kvkDays;

    private AdvisorGameData(
        Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule> costs, Dictionary<int, AdvisorBuilding> prerequisites, IReadOnlyDictionary<int, AdvisorKvkDay> kvkDays, int kvkWindowDays)
    {
        _costs = costs;
        _prerequisites = prerequisites;
        _kvkDays = kvkDays;
        KvkWindowDays = kvkWindowDays;
    }

    /// <summary>No data at all (every table missing).</summary>
    internal static AdvisorGameData Empty { get; } = FromTables(null, null, null, DefaultKvkWindowDays);

    internal const int DefaultKvkWindowDays = 5;

    /// <summary>How many days the KvK prep window lasts (the <c>game.kvk_prep_days</c> setting), whatever rows the table holds.</summary>
    internal int KvkWindowDays { get; }

    /// <summary>The row for a prep day by its own day number (1 first), or null when the table has none: only that day's advice is then missing.</summary>
    internal AdvisorKvkDay? KvkDay(int day) => _kvkDays.GetValueOrDefault(day);

    internal static async Task<AdvisorGameData> LoadAsync(IGameData data, int kvkWindowDays, CancellationToken ct) =>
        FromTables(
            await data.GetAsync(GameTables.BuildingCosts, ct),
            await data.GetAsync(GameTables.TownCenterPrerequisites, ct),
            await data.GetAsync(GameTables.KvkPrepDays, ct),
            kvkWindowDays);

    internal static AdvisorGameData FromTables(GameTable? costs, GameTable? prerequisites, GameTable? kvkDays, int kvkWindowDays = DefaultKvkWindowDays)
    {
        var costMap = new Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule>();
        foreach (var row in costs?.Rows ?? [])
        {
            // A row missing a resource keeps the figures it has (the gaps stay null): only a level or a time that is not there makes the row unusable.
            if (Parse(row.Text("building")) is { } building && row.Int("level") is { } level && row.Int("seconds") is { } seconds)
                costMap[(building, level)] = new(row.Long("bread"), row.Long("wood"), row.Long("stone"), row.Long("iron"), seconds);
        }

        var prereqMap = new Dictionary<int, AdvisorBuilding>();
        foreach (var row in prerequisites?.Rows ?? [])
        {
            if (row.Int("level") is { } level && Parse(row.Text("building")) is { } building)
                prereqMap[level] = building;
        }

        var days = new Dictionary<int, AdvisorKvkDay>();
        foreach (var row in kvkDays?.Rows ?? [])
        {
            if (row.Int("day") is { } day && Enum.TryParse<AdvisorActivity>(row.Text("activity"), ignoreCase: true, out var activity) && row.Text("advice_key") is { } advice)
                days[day] = new(day, activity, advice, row.Text("theme_name_key"));
        }

        return new(costMap, prereqMap, days, kvkWindowDays);
    }

    internal AdvisorUpgradeRule? Cost(AdvisorBuilding building, int level) => _costs.GetValueOrDefault((building, level));

    internal AdvisorBuilding? TownCenterPrerequisite(int level) => _prerequisites.TryGetValue(level, out var b) ? b : null;

    /// <summary>The lowest Town Center level the tables can plan from: one below the lowest level that has a cost (that level is the first upgrade). Null without any Town Center cost.</summary>
    internal int? TownCenterFloor() =>
        _costs.Keys.Where(k => k.Item1 == AdvisorBuilding.TownCenter).Select(k => k.Item2).DefaultIfEmpty(0).Min() is var lowest and > 0 ? lowest - 1 : null;

    /// <summary>The highest Town Center level that has a cost.</summary>
    internal int? TownCenterCeiling() =>
        _costs.Keys.Where(k => k.Item1 == AdvisorBuilding.TownCenter).Select(k => k.Item2).DefaultIfEmpty(0).Max() is var highest and > 0 ? highest : null;

    internal static string Key(AdvisorBuilding building) => char.ToLowerInvariant(building.ToString()[0]) + building.ToString()[1..];

    private static AdvisorBuilding? Parse(string? key) =>
        Enum.TryParse<AdvisorBuilding>(key, ignoreCase: true, out var b) && Enum.IsDefined(b) ? b : null;

    internal static string Label(AdvisorBuilding building) => AdvisorText.Get("Advisor.Building." + building);
}
