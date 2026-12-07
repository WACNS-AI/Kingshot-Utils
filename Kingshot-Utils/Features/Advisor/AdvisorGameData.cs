using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Features.Advisor;

internal enum AdvisorBuilding { TownCenter, Embassy, Barracks, Range, Stable, Academy }

internal sealed record AdvisorUpgradeRule(long Bread, long Wood, long Stone, long Iron, int BaseSeconds);

/// <summary>One KvK prep day: the activity that scores and the resource key of its advice sentence.</summary>
internal sealed record AdvisorKvkDay(AdvisorActivity Activity, string AdviceKey, string? ThemeNameKey);

/// <summary>
/// The game figures the Advisor plans with, read once per request from the game-data tables (<c>building-costs</c>,
/// <c>town-center-prerequisites</c>, <c>kvk-prep-days</c>). A figure the tables lack is null, never a guess: the page then says
/// there is no cost data for that level.
/// </summary>
internal sealed class AdvisorGameData
{
    private readonly Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule> _costs;
    private readonly Dictionary<int, AdvisorBuilding> _prerequisites;

    private AdvisorGameData(
        Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule> costs, Dictionary<int, AdvisorBuilding> prerequisites, IReadOnlyList<AdvisorKvkDay> kvkDays)
    {
        _costs = costs;
        _prerequisites = prerequisites;
        KvkDays = kvkDays;
    }

    /// <summary>No data at all (every table missing).</summary>
    internal static AdvisorGameData Empty { get; } = FromTables(null, null, null);

    /// <summary>KvK prep days in order (day 1 first); empty when the table is missing.</summary>
    internal IReadOnlyList<AdvisorKvkDay> KvkDays { get; }

    internal static async Task<AdvisorGameData> LoadAsync(IGameData data, CancellationToken ct) =>
        FromTables(
            await data.GetAsync(GameTables.BuildingCosts, ct),
            await data.GetAsync(GameTables.TownCenterPrerequisites, ct),
            await data.GetAsync(GameTables.KvkPrepDays, ct));

    internal static AdvisorGameData FromTables(GameTable? costs, GameTable? prerequisites, GameTable? kvkDays)
    {
        var costMap = new Dictionary<(AdvisorBuilding, int), AdvisorUpgradeRule>();
        foreach (var row in costs?.Rows ?? [])
        {
            // A row missing a resource keeps the figures it has: only a level or a time that is not there makes the row unusable.
            if (Parse(row.Text("building")) is { } building && row.Int("level") is { } level && row.Int("seconds") is { } seconds)
                costMap[(building, level)] = new(row.Long("bread") ?? 0, row.Long("wood") ?? 0, row.Long("stone") ?? 0, row.Long("iron") ?? 0, seconds);
        }

        var prereqMap = new Dictionary<int, AdvisorBuilding>();
        foreach (var row in prerequisites?.Rows ?? [])
        {
            if (row.Int("level") is { } level && Parse(row.Text("building")) is { } building)
                prereqMap[level] = building;
        }

        var days = new List<AdvisorKvkDay>();
        foreach (var row in (kvkDays?.Rows ?? []).OrderBy(r => r.Int("day") ?? int.MaxValue))
        {
            if (Enum.TryParse<AdvisorActivity>(row.Text("activity"), ignoreCase: true, out var activity) && row.Text("advice_key") is { } advice)
                days.Add(new(activity, advice, row.Text("theme_name_key")));
        }

        return new(costMap, prereqMap, days);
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
