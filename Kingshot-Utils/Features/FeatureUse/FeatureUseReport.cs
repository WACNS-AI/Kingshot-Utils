using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.FeatureUse;

/// <summary>One stored counter row.</summary>
public sealed class FeatureUseRow
{
    public DateTime WeekStart { get; set; }
    public string Feature { get; set; } = "";
    public string Lang { get; set; } = "";
    public string Role { get; set; } = "";
    public long Hits { get; set; }
}

/// <summary>A feature's hits per week of the window (oldest first, same order as <see cref="FeatureUseReport.Weeks"/>) and in all of it.</summary>
public sealed record FeatureUseLine(string Feature, IReadOnlyList<long> PerWeek, long Total);

/// <summary>What the Feature use page shows: the filtered grid, and the window's totals by language and by role (never filtered).</summary>
public sealed record FeatureUseReport(
    IReadOnlyList<DateOnly> Weeks,
    IReadOnlyList<FeatureUseLine> Lines,
    IReadOnlyList<long> WeekTotals,
    long Total,
    IReadOnlyList<KeyValuePair<string, long>> ByLang,
    IReadOnlyList<KeyValuePair<string, long>> ByRole
)
{
    /// <summary>
    /// Pivots stored rows into the report. <paramref name="weeks"/> is how many weeks end with the week of <paramref name="nowUtc"/>;
    /// <paramref name="lang"/> and <paramref name="role"/> narrow the grid (null or empty: all).
    /// </summary>
    public static FeatureUseReport Build(IEnumerable<FeatureUseRow> rows, DateTime nowUtc, int weeks, string? lang, string? role)
    {
        var last = FeatureUseClassifier.WeekStart(nowUtc);
        var list = Enumerable.Range(0, Math.Max(1, weeks)).Select(i => last.AddDays(-7 * (weeks - 1 - i))).ToList();
        var index = list.Select((w, i) => (w, i)).ToDictionary(x => x.w, x => x.i);
        var grid = new Dictionary<string, long[]>(StringComparer.Ordinal);
        var byLang = new Dictionary<string, long>(StringComparer.Ordinal);
        var byRole = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!index.TryGetValue(DateOnly.FromDateTime(row.WeekStart), out var column))
                continue;
            byLang[row.Lang] = byLang.GetValueOrDefault(row.Lang) + row.Hits;
            byRole[row.Role] = byRole.GetValueOrDefault(row.Role) + row.Hits;
            if ((!string.IsNullOrEmpty(lang) && row.Lang != lang) || (!string.IsNullOrEmpty(role) && row.Role != role))
                continue;
            if (!grid.TryGetValue(row.Feature, out var cells))
                grid[row.Feature] = cells = new long[list.Count];
            cells[column] += row.Hits;
        }

        var lines = grid
            .Select(g => new FeatureUseLine(g.Key, g.Value, g.Value.Sum()))
            .OrderByDescending(l => l.Total)
            .ThenBy(l => l.Feature, StringComparer.Ordinal)
            .ToList();
        var weekTotals = Enumerable.Range(0, list.Count).Select(i => lines.Sum(l => l.PerWeek[i])).ToList();
        return new FeatureUseReport(
            list,
            lines,
            weekTotals,
            weekTotals.Sum(),
            byLang.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).ToList(),
            byRole
                .OrderBy(p => FeatureUseClassifier.RoleNames.ToList().IndexOf(p.Key) is var at and >= 0 ? at : int.MaxValue)
                .ThenBy(p => p.Key, StringComparer.Ordinal)
                .ToList()
        );
    }
}

/// <summary>Reads <c>feature_use</c>.</summary>
public sealed class FeatureUseStore(IMySqlDb db)
{
    public async Task<IReadOnlyList<FeatureUseRow>> RowsAsync(DateOnly fromWeek, CancellationToken ct = default) =>
        await db.QueryAsync<FeatureUseRow>(
            "SELECT week_start AS WeekStart, feature AS Feature, lang AS Lang, role AS Role, hits AS Hits FROM feature_use WHERE week_start >= @from",
            new { from = fromWeek.ToDateTime(TimeOnly.MinValue) },
            readOnly: true,
            ct: ct
        );
}
