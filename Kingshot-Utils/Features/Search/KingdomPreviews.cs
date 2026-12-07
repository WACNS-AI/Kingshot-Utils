using System.Globalization;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Search;

/// <summary>What the kingdom row shows (S3 §5.3): power rank and facts from the latest stored snapshot, the KvK opponent and the kingdom's name when known.</summary>
public sealed record KingdomPreview(int Kid, string? Name, long? Power, long? Players, long? Rank, int? Opponent, DateTime? Day);

/// <summary>Stored data only: <c>kingdom_snapshots</c> and <c>kvk_matchups</c>. Never calls the game's API.</summary>
public sealed class KingdomPreviews(IMySqlDb db)
{
    private const int MaxDigits = 5;

    /// <summary>
    /// Kingdom numbers whose decimal text starts with <paramref name="digits"/>, from the stored snapshots, at most <paramref name="limit"/>.
    /// Done as number ranges (24 is 24, 240-249, 2400-2499, ...), so the primary key serves it.
    /// </summary>
    public async Task<IReadOnlyList<int>> StartingWithAsync(string digits, int limit, CancellationToken ct)
    {
        if (digits.Length is < 1 or > MaxDigits || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
            return [];
        var args = new Dictionary<string, object> { ["limit"] = limit };
        var ranges = new List<string>();
        long low = n;
        long span = 1;
        for (var i = 0; i + digits.Length <= MaxDigits; i++)
        {
            args[$"a{i}"] = low;
            args[$"b{i}"] = low + span - 1;
            ranges.Add($"kid BETWEEN @a{i} AND @b{i}");
            low *= 10;
            span *= 10;
        }

        var rows = await db.QueryAsync<int>($"SELECT DISTINCT kid FROM kingdom_snapshots WHERE {string.Join(" OR ", ranges)} ORDER BY kid LIMIT @limit", args, readOnly: true, ct: ct);
        return rows;
    }

    /// <summary>Kingdoms whose KvK name starts with <paramref name="like"/> (already escaped for LIKE).</summary>
    public async Task<IReadOnlyList<int>> NamedAsync(string like, int limit, CancellationToken ct) =>
        await db.QueryAsync<int>(
            "SELECT kid FROM kvk_matchups WHERE name LIKE CONCAT(@like, '%') ORDER BY kid LIMIT @limit",
            new { like, limit },
            readOnly: true,
            ct: ct
        );

    /// <summary>The preview of each kingdom (one with nothing stored is simply absent from the result).</summary>
    public async Task<IReadOnlyDictionary<int, KingdomPreview>> PreviewAsync(IReadOnlyCollection<int> kids, CancellationToken ct)
    {
        var result = new Dictionary<int, KingdomPreview>();
        if (kids.Count == 0)
            return result;
        var ids = kids.Distinct().ToArray();

        // The rank counts the kingdoms of the same day with more power (ix_kingdom_snapshots_day_power).
        var facts = await db.QueryAsync<FactRow>(
            """
            SELECT s.kid AS Kid, s.day AS Day, s.power AS Power, s.player_count AS Players,
                   CASE WHEN s.power IS NULL THEN NULL
                        ELSE 1 + (SELECT COUNT(*) FROM kingdom_snapshots x WHERE x.day = s.day AND x.power > s.power) END AS PowerRank
            FROM kingdom_snapshots s
            JOIN (SELECT kid, MAX(day) AS day FROM kingdom_snapshots WHERE kid IN @ids GROUP BY kid) m ON m.kid = s.kid AND m.day = s.day
            """,
            new { ids },
            readOnly: true,
            ct: ct
        );
        var pairings = await db.QueryAsync<PairRow>(
            "SELECT kid AS Kid, name AS Name, opponent_kid AS Opponent FROM kvk_matchups WHERE kid IN @ids "
                + "UNION ALL SELECT opponent_kid, opponent_name, kid FROM kvk_matchups WHERE opponent_kid IN @ids",
            new { ids },
            readOnly: true,
            ct: ct
        );

        foreach (var kid in ids)
        {
            var f = facts.FirstOrDefault(x => x.Kid == kid);
            var p = pairings.FirstOrDefault(x => x.Kid == kid);
            if (f is null && p is null)
                continue;
            result[kid] = new KingdomPreview(kid, p?.Name, f?.Power, f?.Players, f?.PowerRank, p?.Opponent, f is null ? null : DateTime.SpecifyKind(f.Day, DateTimeKind.Utc));
        }

        return result;
    }

    private sealed class FactRow
    {
        public int Kid { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public long? Players { get; set; }
        public long? PowerRank { get; set; }
    }

    private sealed class PairRow
    {
        public int Kid { get; set; }
        public string? Name { get; set; }
        public int? Opponent { get; set; }
    }
}
