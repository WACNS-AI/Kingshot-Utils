using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>The Advisor's figures as the first-start seed holds them, without a database.</summary>
internal static class SeededAdvisorData
{
    public static AdvisorGameData Value { get; } = From(new AdvisorGameTableSeeds().Seeds().Select(d => d.ToTable()).ToList());

    public static AdvisorGameData From(IReadOnlyList<GameTable> tables) =>
        AdvisorGameData.FromTables(
            tables.FirstOrDefault(t => t.Slug == GameTables.BuildingCosts),
            tables.FirstOrDefault(t => t.Slug == GameTables.TownCenterPrerequisites),
            tables.FirstOrDefault(t => t.Slug == GameTables.KvkPrepDays));
}
