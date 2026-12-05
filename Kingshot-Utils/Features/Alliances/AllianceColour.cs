using System.Text;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>
/// One wool colour per alliance. Maps an alliance's permanent id to one of the six series tokens
/// (<c>--k-series-1</c> to <c>--k-series-6</c>), so an alliance looks the same on every page.
/// <para>
/// API for views and later tasks:
/// <c>AllianceColour.Index(aid, tag)</c> gives 1..<see cref="Count"/>;
/// <c>AllianceColour.CssClass(index)</c> gives <c>ally-c{n}</c>, which sets the custom property <c>--ally</c>
/// (a token reference, never a hex); style with <c>var(--ally)</c>, e.g. the <c>.ally-swatch</c> and
/// <c>.ally-bar</c> classes; <c>AllianceColour.Pair(a, b)</c> gives two indexes that always differ.
/// </para>
/// </summary>
public static class AllianceColour
{
    /// <summary>Number of series tokens (<c>--k-series-1</c> to <c>--k-series-6</c>); every index and pair stays inside it.</summary>
    public const int SeriesCount = 6;

    /// <summary>Colours an alliance can take (equal to <see cref="SeriesCount"/>, so no two indexes share a token).</summary>
    public const int Count = SeriesCount;

    /// <summary>
    /// Colour index 1..<see cref="Count"/> for an alliance. Uses <paramref name="aid"/> when it is positive
    /// (consecutive ids spread evenly), otherwise a stable FNV-1a hash of the tag's UTF-8 bytes (case-sensitive,
    /// so "Nam" and "NAM" are different alliances). With neither, returns 1.
    /// </summary>
    public static int Index(long? aid, string? tag)
    {
        if (aid is > 0)
            return (int)(aid.Value % Count) + 1;
        if (string.IsNullOrEmpty(tag))
            return 1;

        uint hash = 2166136261;
        foreach (var b in Encoding.UTF8.GetBytes(tag))
        {
            hash = unchecked((hash ^ b) * 16777619);
        }

        return (int)(hash % Count) + 1;
    }

    /// <summary>
    /// Indexes for two alliances shown side by side. Side A keeps its colour; when both map to the same one,
    /// side B takes the next colour (wrapping from <see cref="Count"/> to 1).
    /// </summary>
    public static (int A, int B) Pair((long? Aid, string? Tag) a, (long? Aid, string? Tag) b)
    {
        var ia = Index(a.Aid, a.Tag);
        var ib = Index(b.Aid, b.Tag);
        return (ia, ib == ia ? ia % Count + 1 : ib);
    }

    /// <summary>The CSS class that sets <c>--ally</c> for an index (out-of-range values wrap), e.g. <c>ally-c3</c>.</summary>
    public static string CssClass(int index) => $"ally-c{((index - 1) % Count + Count) % Count + 1}";

    /// <summary>The series token number 1..<see cref="SeriesCount"/> for an index (out-of-range values wrap).</summary>
    public static int SeriesToken(int index) => ((index - 1) % SeriesCount + SeriesCount) % SeriesCount + 1;

    /// <summary>The inline style of a v2 swatch or bar: <c>--ally</c> set to one of the <c>--k-series-n</c> tokens.</summary>
    public static string SwatchStyle(int index) => $"--ally: var(--k-series-{SeriesToken(index)})";
}
