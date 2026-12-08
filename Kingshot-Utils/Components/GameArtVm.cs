using System.Globalization;

namespace Kingshot_Utils.Components;

/// <summary>What a piece of game art shows: a hero portrait, a gear icon, an alliance flag or a player avatar.</summary>
public enum KGameArtKind
{
    Hero,
    Gear,
    Flag,
    Avatar,
}

/// <summary>
/// One piece of game art for <c>K/_GameArt</c>. <see cref="ImageHash"/> is the image store's hash (our own <c>/img/&lt;hash&gt;</c> link; never a
/// remote URL): when it is null or not a hash the partial draws a monogram (initials on the quality colour; for gear, a slot glyph).
/// <see cref="Quality"/> is 1 (common) to 5 (legendary) or null when unknown (a neutral ring). <see cref="Size"/> is in pixels: 64 lineup,
/// 56 pass, 48 rows, 40 roster, 32 gear. <see cref="Slot"/> picks the gear glyph (cap, watch, coat, pants; anything else a generic one).
/// </summary>
public sealed record GameArtVm(KGameArtKind Kind, string? Name, string? ImageHash, int? Quality, int Size, string? Slot = null)
{
    public const int MinQuality = 1;
    public const int MaxQuality = 5;

    /// <summary>The quality when it is 1 to 5, otherwise null.</summary>
    public int? Tier => Quality is >= MinQuality and <= MaxQuality ? Quality : null;
}

/// <summary>The one or two letters a monogram shows.</summary>
public static class GameArtInitials
{
    /// <summary>
    /// The first letter of the first two words; a single word gives its first two letters; no name gives "?". Works by text element, so
    /// Arabic letters and accented letters count as one each.
    /// </summary>
    public static string Of(string? name)
    {
        var words = (name ?? "").Split([' ', '\t', '-', '_', '\'', '’'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return "?";
        var first = Elements(words[0]);
        if (first.Count == 0)
            return "?";
        var letters = words.Length > 1 && Elements(words[1]) is { Count: > 0 } second ? first[0] + second[0] : string.Concat(first.Take(2));
        return letters.ToUpper(CultureInfo.InvariantCulture);
    }

    private static List<string> Elements(string word)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(word);
        while (e.MoveNext())
        {
            var t = (string)e.Current;
            if (char.IsLetterOrDigit(t, 0))
                list.Add(t);
        }

        return list;
    }
}
