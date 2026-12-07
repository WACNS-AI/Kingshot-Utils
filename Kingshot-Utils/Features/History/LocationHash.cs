using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.History;

/// <summary>
/// The stored stand-in for a player's city location: <c>CRC32(CONCAT(x, ':', y))</c>, the same value MySQL's <c>CRC32()</c> gives. Coordinates never reach
/// the database (spec S4 D2): a changed hash only says "moved city", it cannot be turned back into a place.
/// </summary>
public static class LocationHash
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }

    /// <summary>CRC-32 (zlib / IEEE) of the UTF-8 bytes of <paramref name="text"/>.</summary>
    public static uint Crc32(string text)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in Encoding.UTF8.GetBytes(text))
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    /// <summary>The hash of a location, or null when either coordinate is missing (a hidden or unknown location).</summary>
    public static uint? Of(int? x, int? y) =>
        x is { } px && y is { } py ? Crc32(string.Create(CultureInfo.InvariantCulture, $"{px}:{py}")) : null;
}
