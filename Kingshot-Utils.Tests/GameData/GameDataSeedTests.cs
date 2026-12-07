using System.Xml.Linq;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Tests.Advisor;

namespace Kingshot_Utils.Tests.GameData;

public sealed class GameDataSeedTests
{
    private static readonly IReadOnlyList<GameTable> Tables = new AdvisorGameTableSeeds().Seeds().Select(d => d.ToTable()).ToList();

    private static GameTable Table(string slug) => Tables.Single(t => t.Slug == slug);

    private static long Total(GameTable table, string building) =>
        table.Rows.Where(r => r.Text("building") == building)
            .Sum(r => r.Long("bread")!.Value + r.Long("wood")!.Value + r.Long("stone")!.Value + r.Long("iron")!.Value + r.Int("seconds")!.Value);

    // The sums and row counts of the old AdvisorUpgradeCatalog.cs arrays (taken from the file before it was deleted), so a typo in the seed fails here.
    [Theory]
    [InlineData("townCenter", 6, 2_378_977_520L)]
    [InlineData("embassy", 29, 604_217_410L)]
    [InlineData("academy", 29, 1_185_257_224L)]
    [InlineData("barracks", 29, 1_029_203_484L)]
    [InlineData("range", 29, 1_029_203_484L)]
    [InlineData("stable", 29, 1_029_203_484L)]
    public void BuildingCostRowsEqualTheOldCatalog(string building, int rows, long total)
    {
        var table = Table(GameTables.BuildingCosts);
        Assert.Equal(rows, table.Rows.Count(r => r.Text("building") == building));
        Assert.Equal(total, Total(table, building));
    }

    [Fact]
    public void TownCenter26KeepsTheFiguresTheAdvisorHadInCode()
    {
        var row = Table(GameTables.BuildingCosts).Row("townCenter:26")!;
        Assert.Equal(100_000_000L, row.Long("bread"));
        Assert.Equal(100_000_000L, row.Long("wood"));
        Assert.Equal(21_000_000L, row.Long("stone"));
        Assert.Equal(5_200_000L, row.Long("iron"));
        Assert.Equal(1_823_160, row.Int("seconds"));
        Assert.Equal(26, row.Int("level"));
    }

    [Fact]
    public void TownCenterPrerequisitesRotateBarracksRangeStableAcademy()
    {
        var table = Table(GameTables.TownCenterPrerequisites);
        Assert.Equal(["barracks", "range", "stable", "academy", "barracks", "range"], Enumerable.Range(25, 6).Select(l => table.Row(GameTables.PrerequisiteRowKey(l))!.Text("building")));
        var data = SeededAdvisorData.Value;
        Assert.Equal(AdvisorBuilding.Stable, data.TownCenterPrerequisite(27));
        Assert.Null(data.TownCenterPrerequisite(31));
    }

    [Fact]
    public void KvkPrepDaysKeepTheOldActivityOrderAndPointAtTheAdviceStrings()
    {
        var table = Table(GameTables.KvkPrepDays);
        Assert.Equal(5, table.Rows.Count);
        Assert.Equal(["Building", "Research", "HeroesAndPets", "Training", "Gear"], table.Rows.Select(r => r.Text("activity")));
        Assert.Equal(["Advisor.KvkStage.1", "Advisor.KvkStage.2", "Advisor.KvkStage.3", "Advisor.KvkStage.4", "Advisor.KvkStage.5"], table.Rows.Select(r => r.Text("advice_key")));
        Assert.Equal("Kvk.Theme.HeroesAndPets", table.Row("day:3")!.Text("theme_name_key"));
        Assert.Equal(
            [AdvisorActivity.Building, AdvisorActivity.Research, AdvisorActivity.HeroesAndPets, AdvisorActivity.Training, AdvisorActivity.Gear],
            Enumerable.Range(1, 5).Select(d => SeededAdvisorData.Value.KvkDay(d)!.Activity));
    }

    [Fact]
    public void BuildingCostsCarryTheOldSourceAndDate()
    {
        var table = Table(GameTables.BuildingCosts);
        Assert.Equal("Kingshot Database building tables", table.SourceText);
        Assert.Equal("https://kingshotdata.com/buildings/town-center/", table.SourceUrl);
        Assert.Equal(new DateOnly(2026, 11, 27), table.CheckedOn);
        Assert.Null(table.LicenseNote);
    }

    [Fact]
    public void EveryTableHasEnglishAndArabicNamesAndEveryTextKeyExistsInBothLanguages()
    {
        var en = ResxKeys("SharedResource.resx");
        var ar = ResxKeys("SharedResource.ar.resx");
        var missing = new List<string>();
        foreach (var t in Tables)
        {
            foreach (var lang in new[] { "en", "ar" })
            {
                if (string.IsNullOrWhiteSpace(t.Names.GetValueOrDefault(lang)) || string.IsNullOrWhiteSpace(t.Descriptions?.GetValueOrDefault(lang)))
                    missing.Add($"{t.Slug}: no {lang} name or description");
            }

            var keys = t.Columns.Select(c => c.LabelKey).Where(k => k is not null).Cast<string>()
                .Concat(t.Rows.SelectMany(r => new[] { r.Text("theme_name_key"), r.Text("advice_key") }).Where(k => k is not null).Cast<string>());
            foreach (var key in keys.Distinct())
            {
                if (!en.Contains(key))
                    missing.Add($"{key}: no English text");
                if (!ar.Contains(key))
                    missing.Add($"{key}: no Arabic text");
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void RowGettersReturnNullForWhatIsMissingInsteadOfZero()
    {
        var row = new GameTable(0, "x", new Dictionary<string, string>(), null, [], null, null, null, null, 0, DateTime.UnixEpoch, null,
            [new GameRow("a", 0, new Dictionary<string, System.Text.Json.JsonElement> { ["n"] = System.Text.Json.JsonSerializer.SerializeToElement(5), ["t"] = System.Text.Json.JsonSerializer.SerializeToElement((string?)null) })]).Row("a")!;
        Assert.Equal(5L, row.Long("n"));
        Assert.Null(row.Long("missing"));
        Assert.Null(row.Text("t"));
        Assert.False(row.Has("t"));
        Assert.Null(row.Bool("n"));
    }

    [Fact]
    public void ATableIsStaleWhenCheckedLongAgoOrNever()
    {
        var table = Table(GameTables.BuildingCosts);
        Assert.False(table.IsStale(new DateOnly(2026, 12, 7), 90));
        Assert.True(table.IsStale(new DateOnly(2027, 3, 1), 90));
        Assert.True(Table(GameTables.KvkPrepDays).IsStale(new DateOnly(2026, 12, 7), 90)); // never checked
    }

    private static HashSet<string> ResxKeys(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        return XDocument.Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file)).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
    }
}
