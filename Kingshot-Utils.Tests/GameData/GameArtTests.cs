using Kingshot_Utils.Components;
using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Tests.GameData;

public sealed class GameArtTests
{
    private static readonly IReadOnlyList<GameTable> Tables = new GameArtTableSeeds().Seeds().Select(d => d.ToTable()).ToList();

    [Theory]
    [InlineData("Amadeus", "AM")]
    [InlineData("Long Fei", "LF")]
    [InlineData("zoe", "ZO")]
    [InlineData("Q", "Q")]
    [InlineData("أماديوس", "أم")]
    [InlineData("  ", "?")]
    [InlineData(null, "?")]
    [InlineData("---", "?")]
    public void InitialsAreOneOrTwoLetters(string? name, string expected) => Assert.Equal(expected, GameArtInitials.Of(name));

    [Fact]
    public void QualityOutsideOneToFiveHasNoTier()
    {
        Assert.Null(new GameArtVm(KGameArtKind.Hero, "x", null, 0, 64).Tier);
        Assert.Null(new GameArtVm(KGameArtKind.Hero, "x", null, 6, 64).Tier);
        Assert.Null(new GameArtVm(KGameArtKind.Hero, "x", null, null, 64).Tier);
        Assert.Equal(3, new GameArtVm(KGameArtKind.Hero, "x", null, 3, 64).Tier);
    }

    [Fact]
    public void SeedHoldsNamesAndTiersAndNoArtUrl()
    {
        var heroes = Tables.Single(t => t.Slug == GameArtTables.Heroes);
        Assert.Equal(GameArtTableSeeds.Heroes.Length, heroes.Rows.Count);
        Assert.All(heroes.Rows, r =>
        {
            Assert.False(r.Has(GameArtTables.PortraitUrl));
            Assert.InRange(r.Int(GameArtTables.Quality)!.Value, 1, 5);
            Assert.Equal("GameArt.Hero." + r.RowKey, r.Text(GameArtTables.NameKey));
        });

        var gear = Tables.Single(t => t.Slug == GameArtTables.GearIcons);
        Assert.Equal(GameArtTables.GearSlots.Count * 5, gear.Rows.Count);
        Assert.All(gear.Rows, r => Assert.False(r.Has(GameArtTables.IconUrl)));
        Assert.NotNull(gear.Row("cap:5"));
    }

    [Fact]
    public void EverySeededHeroNameAndSlotHasEnglishAndArabicText()
    {
        var keys = GameArtTableSeeds.Heroes.Select(h => "GameArt.Hero." + h.Id).Concat(GameArtTables.GearSlots.Select(s => "GameArt.Slot." + s)).ToList();
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var names = System.Xml.Linq.XDocument.Load(ResourcePath(file)).Descendants("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
            Assert.All(keys, key => Assert.Contains(key, names));
        }
    }

    private static string ResourcePath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources", file)))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file);
    }
}
