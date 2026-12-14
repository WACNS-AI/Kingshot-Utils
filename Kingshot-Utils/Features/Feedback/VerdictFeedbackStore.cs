using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Feedback;

/// <summary>Votes summed over a window for one verdict kind on one page kind.</summary>
public sealed record VerdictFeedbackRow(string Surface, string VerdictKey, long Useful, long NotUseful)
{
    public long Votes => Useful + NotUseful;

    /// <summary>The share of "useful" among all votes, 0 to 100 (0 when nobody voted).</summary>
    public double UsefulPercent => Votes == 0 ? 0 : Useful * 100.0 / Votes;
}

/// <summary>All SQL of the "Was this useful?" counters (<c>verdict_feedback_daily</c>). No user, address or id is ever passed in.</summary>
public sealed class VerdictFeedbackStore(IMySqlDb db)
{
    public Task RecordAsync(DateOnly day, string surface, string verdictKey, string lang, bool useful, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO verdict_feedback_daily (day, surface, verdict_key, lang, useful, not_useful) VALUES (@day, @surface, @key, @lang, @useful, @notUseful) "
                + "AS new ON DUPLICATE KEY UPDATE useful = verdict_feedback_daily.useful + new.useful, not_useful = verdict_feedback_daily.not_useful + new.not_useful",
            new
            {
                day = day.ToDateTime(TimeOnly.MinValue),
                surface,
                key = verdictKey,
                lang,
                useful = useful ? 1 : 0,
                notUseful = useful ? 0 : 1,
            },
            ct
        );

    /// <summary>Votes from <paramref name="fromDay"/> on, summed over days and languages, for the admin report.</summary>
    public async Task<IReadOnlyList<VerdictFeedbackRow>> SummaryAsync(DateOnly fromDay, CancellationToken ct)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT surface AS Surface, verdict_key AS VerdictKey, CAST(SUM(useful) AS SIGNED) AS Useful, CAST(SUM(not_useful) AS SIGNED) AS NotUseful "
                + "FROM verdict_feedback_daily WHERE day >= @from GROUP BY surface, verdict_key ORDER BY surface, verdict_key",
            new { from = fromDay.ToDateTime(TimeOnly.MinValue) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new VerdictFeedbackRow(r.Surface, r.VerdictKey, r.Useful, r.NotUseful)).ToList();
    }

    private sealed class Row
    {
        public string Surface { get; set; } = "";
        public string VerdictKey { get; set; } = "";
        public long Useful { get; set; }
        public long NotUseful { get; set; }
    }

    public Task<int> PurgeAsync(DateOnly beforeDay, CancellationToken ct) =>
        db.ExecuteAsync(
            "DELETE FROM verdict_feedback_daily WHERE day < @before",
            new { before = beforeDay.ToDateTime(TimeOnly.MinValue) },
            ct
        );
}
