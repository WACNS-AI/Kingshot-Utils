namespace Kingshot_Utils.GameData;

/// <summary>Where a table's first-start rows come from. DC-9 adds its own source (heroes, gear icons) the same way: register another <see cref="IGameTableSeedSource"/>.</summary>
public interface IGameTableSeedSource
{
    IEnumerable<GameTableDraft> Seeds();
}

/// <summary>Slugs and row keys of the tables the site itself reads, in one place so a typo cannot hide.</summary>
public static class GameTables
{
    public const string BuildingCosts = "building-costs";
    public const string TownCenterPrerequisites = "town-center-prerequisites";
    public const string KvkPrepDays = "kvk-prep-days";

    /// <summary>The names of the kingdom office ids a player copy carries (S4-d). Seeded empty: the owner fills the rows in Admin > Game data; until then the profile says "Office {n}".</summary>
    public const string KingdomOffices = "kingdom-offices";

    /// <summary>A building cost row key: <c>townCenter:26</c>.</summary>
    public static string BuildingRowKey(string building, int level) => building + ":" + level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string PrerequisiteRowKey(int level) => "level:" + level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string KvkDayRowKey(int day) => "day:" + day.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The three tables the Advisor reads (S2-7), built from the values the Advisor used to hold in code.</summary>
public sealed class AdvisorGameTableSeeds : IGameTableSeedSource
{
    // Building keys as stored in a row's "building" column, in the order the Advisor lists them.
    internal static readonly string[] Buildings = ["townCenter", "embassy", "barracks", "range", "stable", "academy"];

    public IEnumerable<GameTableDraft> Seeds() => [BuildingCosts(), TownCenterPrerequisites(), KvkPrepDays()];

    private static GameTableDraft BuildingCosts()
    {
        var rows = new List<GameRowDraft>();
        void Add(string building, int firstLevel, BuildingCostSeed.Cost[] costs)
        {
            for (var i = 0; i < costs.Length; i++)
            {
                var level = firstLevel + i;
                var c = costs[i];
                rows.Add(new(GameTables.BuildingRowKey(building, level), new Dictionary<string, object?>
                {
                    ["building"] = building,
                    ["level"] = level,
                    ["bread"] = c.Bread,
                    ["wood"] = c.Wood,
                    ["stone"] = c.Stone,
                    ["iron"] = c.Iron,
                    ["seconds"] = c.Seconds,
                }));
            }
        }

        Add("townCenter", BuildingCostSeed.TownCenterFirstLevel, BuildingCostSeed.TownCenter);
        Add("embassy", BuildingCostSeed.OtherFirstLevel, BuildingCostSeed.Embassy);
        // Barracks, Range and Stable share one table on the source site.
        Add("barracks", BuildingCostSeed.OtherFirstLevel, BuildingCostSeed.Training);
        Add("range", BuildingCostSeed.OtherFirstLevel, BuildingCostSeed.Training);
        Add("stable", BuildingCostSeed.OtherFirstLevel, BuildingCostSeed.Training);
        Add("academy", BuildingCostSeed.OtherFirstLevel, BuildingCostSeed.Academy);
        return new(
            GameTables.BuildingCosts,
            Names("Building costs", "تكاليف المباني"),
            Names("Resources and base build time for each building level, before any construction speed bonus.", "الموارد ووقت البناء الأساسي لكل مستوى مبنى، قبل أي مكافأة سرعة بناء."),
            [
                new("building", GameColumnTypes.Text, "GameData.Column.Building", null, true),
                new("level", GameColumnTypes.Int, "GameData.Column.Level", null, true),
                new("bread", GameColumnTypes.Long, "Advisor.Resource.Bread"),
                new("wood", GameColumnTypes.Long, "Advisor.Resource.Wood"),
                new("stone", GameColumnTypes.Long, "Advisor.Resource.Stone"),
                new("iron", GameColumnTypes.Long, "Advisor.Resource.Iron"),
                new("seconds", GameColumnTypes.Seconds, "GameData.Column.BuildTime", "s"),
            ],
            BuildingCostSeed.SourceText, BuildingCostSeed.SourceUrl, BuildingCostSeed.CheckedOn, null, 10, rows);
    }

    private static GameTableDraft TownCenterPrerequisites()
    {
        // The building a Town Center level needs one level below it (25 and 29 Barracks, 26 and 30 Range, 27 Stable, 28 Academy).
        (int Level, string Building)[] needs = [(25, "barracks"), (26, "range"), (27, "stable"), (28, "academy"), (29, "barracks"), (30, "range")];
        return new(
            GameTables.TownCenterPrerequisites,
            Names("Town Center prerequisites", "متطلبات مركز المدينة"),
            Names("The building that must be one level below a Town Center level before it can be upgraded.", "المبنى الذي يجب أن يكون بمستوى أقل بواحد قبل ترقية مركز المدينة إلى هذا المستوى."),
            [
                new("level", GameColumnTypes.Int, "GameData.Column.Level", null, true),
                new("building", GameColumnTypes.Text, "GameData.Column.RequiredBuilding", null, true),
            ],
            BuildingCostSeed.SourceText, BuildingCostSeed.SourceUrl, BuildingCostSeed.CheckedOn, null, 20,
            needs.Select(n => new GameRowDraft(GameTables.PrerequisiteRowKey(n.Level), new Dictionary<string, object?> { ["level"] = n.Level, ["building"] = n.Building })).ToList());
    }

    private static GameTableDraft KvkPrepDays()
    {
        // One theme per prep day, in order. The advice text is the Advisor.KvkStage.N resource; the short name is Kvk.Theme.* (S5 shows "today is {theme} day").
        string[] days = ["Building", "Research", "HeroesAndPets", "Training", "Gear"];
        return new(
            GameTables.KvkPrepDays,
            Names("KvK prep days", "أيام التحضير لحرب المملكات"),
            Names("The activity that scores on each day of KvK preparation.", "النشاط الذي يحتسب نقاطه في كل يوم من أيام التحضير لحرب المملكات."),
            [
                new("day", GameColumnTypes.Int, "GameData.Column.Day", null, true),
                new("activity", GameColumnTypes.Text, "GameData.Column.Activity", null, true),
                new("theme_name_key", GameColumnTypes.Text, "GameData.Column.ThemeNameKey", null, true),
                new("advice_key", GameColumnTypes.Text, "GameData.Column.AdviceKey", null, true),
            ],
            null, null, null, null, 30,
            days.Select((activity, i) => new GameRowDraft(GameTables.KvkDayRowKey(i + 1), new Dictionary<string, object?>
            {
                ["day"] = i + 1,
                ["activity"] = activity,
                ["theme_name_key"] = "Kvk.Theme." + activity,
                ["advice_key"] = "Advisor.KvkStage." + (i + 1),
            })).ToList());
    }

    private static Dictionary<string, string> Names(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };
}

/// <summary>
/// The empty <c>kingdom-offices</c> table (spec S4 §4.5.2): one row per office id with a name per language. No figure is invented: the rows are the
/// owner's to enter, and the profile shows "Office {n}" for an id with no row.
/// </summary>
public sealed class OfficeGameTableSeeds : IGameTableSeedSource
{
    public IEnumerable<GameTableDraft> Seeds() =>
    [
        new(
            GameTables.KingdomOffices,
            new Dictionary<string, string> { ["en"] = "Kingdom offices", ["ar"] = "مناصب المملكة" },
            new Dictionary<string, string> { ["en"] = "The name of each kingdom office id, as the player page shows it.", ["ar"] = "اسم كل رقم منصب في المملكة كما تعرضه صفحة اللاعب." },
            [
                new("id", GameColumnTypes.Int, "GameData.Column.Id", null, true),
                new("name_en", GameColumnTypes.Text, "GameData.Column.NameEn"),
                new("name_ar", GameColumnTypes.Text, "GameData.Column.NameAr"),
            ],
            null, null, null, null, 30, []),
    ];
}
