using Kingshot_Utils.Components;

namespace Kingshot_Utils.GameData;

/// <summary>Slugs, row keys and columns of the two game-art tables, in one place so a typo cannot hide.</summary>
public static class GameArtTables
{
    public const string Heroes = "heroes";
    public const string GearIcons = "gear-icons";

    public const string HeroId = "hero_id";
    public const string NameKey = "name_key";
    public const string PortraitUrl = "portrait_url";
    public const string Quality = "quality";
    public const string Source = "source";
    public const string CheckedOn = "checked_on";
    public const string Slot = "slot";
    public const string IconUrl = "icon_url";

    /// <summary>The gear slots the game has, in the order the profile lists them.</summary>
    public static readonly IReadOnlyList<string> GearSlots = ["cap", "watch", "coat", "pants"];

    public static string GearRowKey(string slot, int quality) => slot + ":" + quality.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// DC-9: the <c>heroes</c> and <c>gear-icons</c> tables, seeded with names and quality tiers only. Every art URL is null: no game or community
/// art is copied into the repository or linked from it. The owner fills <c>portrait_url</c> and <c>icon_url</c> in Admin > Game data, from a
/// set whose licence allows reuse; until then every hero and gear piece is drawn as a monogram. The quality of a hero is the owner's to check
/// (the table has no "checked on" date, so it shows as never checked).
/// </summary>
public sealed class GameArtTableSeeds : IGameTableSeedSource
{
    private const string SeedNote = "Names and quality tiers only. No art is bundled: add a link to art you may reuse in each row's URL column.";

    // Hero id and quality (1 common to 5 legendary). Names are the resource keys GameArt.Hero.<id>.
    internal static readonly (string Id, int Quality)[] Heroes =
    [
        ("amadeus", 5), ("saul", 5), ("helga", 5), ("jabel", 5), ("chenko", 5), ("amane", 5),
        ("yeonwoo", 5), ("zoe", 5), ("diana", 5), ("hilde", 4), ("marlin", 4), ("petra", 4),
    ];

    public IEnumerable<GameTableDraft> Seeds() => [HeroTable(), GearTable()];

    private static GameTableDraft HeroTable() =>
        new(
            GameArtTables.Heroes,
            Names("Heroes", "الأبطال"),
            Names("Each hero's name, quality tier and portrait link. A hero with no link is drawn as a monogram.", "اسم كل بطل ودرجة جودته ورابط صورته. البطل بلا رابط يُرسم بحروفه الأولى."),
            [
                new(GameArtTables.HeroId, GameColumnTypes.Text, "GameArt.Column.HeroId", null, true),
                new(GameArtTables.NameKey, GameColumnTypes.Text, "GameArt.Column.NameKey", null, true),
                new(GameArtTables.PortraitUrl, GameColumnTypes.Text, "GameArt.Column.PortraitUrl"),
                new(GameArtTables.Quality, GameColumnTypes.Int, "GameArt.Column.Quality", null, true),
                new(GameArtTables.Source, GameColumnTypes.Text, "GameArt.Column.Source"),
                new(GameArtTables.CheckedOn, GameColumnTypes.Text, "GameArt.Column.CheckedOn"),
            ],
            SeedNote, null, null, "No art is bundled. Only add art whose licence allows reuse, and say where it came from in the source column.", 40,
            Heroes.Select(h => new GameRowDraft(h.Id, new Dictionary<string, object?>
            {
                [GameArtTables.HeroId] = h.Id,
                [GameArtTables.NameKey] = "GameArt.Hero." + h.Id,
                [GameArtTables.PortraitUrl] = null,
                [GameArtTables.Quality] = h.Quality,
                [GameArtTables.Source] = null,
                [GameArtTables.CheckedOn] = null,
            })).ToList());

    private static GameTableDraft GearTable() =>
        new(
            GameArtTables.GearIcons,
            Names("Gear icons", "أيقونات العتاد"),
            Names("One row per gear slot and quality tier, with its icon link. A row with no link is drawn as the slot's own glyph.", "صف لكل خانة عتاد ودرجة جودة مع رابط أيقونته. الصف بلا رابط يُرسم برمز الخانة."),
            [
                new(GameArtTables.Slot, GameColumnTypes.Text, "GameArt.Column.Slot", null, true),
                new(GameArtTables.Quality, GameColumnTypes.Int, "GameArt.Column.Quality", null, true),
                new(GameArtTables.IconUrl, GameColumnTypes.Text, "GameArt.Column.IconUrl"),
                new(GameArtTables.Source, GameColumnTypes.Text, "GameArt.Column.Source"),
                new(GameArtTables.CheckedOn, GameColumnTypes.Text, "GameArt.Column.CheckedOn"),
            ],
            SeedNote, null, null, "No art is bundled. Only add art whose licence allows reuse, and say where it came from in the source column.", 50,
            GameArtTables.GearSlots.SelectMany(slot => Enumerable.Range(GameArtVm.MinQuality, GameArtVm.MaxQuality - GameArtVm.MinQuality + 1).Select(q => new GameRowDraft(GameArtTables.GearRowKey(slot, q), new Dictionary<string, object?>
            {
                [GameArtTables.Slot] = slot,
                [GameArtTables.Quality] = q,
                [GameArtTables.IconUrl] = null,
                [GameArtTables.Source] = null,
                [GameArtTables.CheckedOn] = null,
            }))).ToList());

    private static Dictionary<string, string> Names(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };
}
