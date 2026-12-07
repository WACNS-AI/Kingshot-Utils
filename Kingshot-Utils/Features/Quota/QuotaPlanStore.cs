using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Quota;

/// <summary>One consumer's day: what the plan said and what <c>api_calls</c> shows.</summary>
public sealed record QuotaPlanDay(DateOnly Day, string ConsumerKey, double Planned, int? Observed, int? ObservedCharged);

/// <summary>A day's totals over every consumer (the page's history table).</summary>
public sealed record QuotaPlanDayTotal(DateOnly Day, double Planned, long Observed, long ObservedCharged);

/// <summary><c>quota_plan_days</c>: the daily record of planned against observed calls.</summary>
public sealed class QuotaPlanStore(IMySqlDb db)
{
    public async Task<bool> HasDayAsync(DateOnly day, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM quota_plan_days WHERE day = @day", new { day = day.ToDateTime(TimeOnly.MinValue) }, ct).ConfigureAwait(false) > 0;

    public async Task SaveDayAsync(IReadOnlyList<QuotaPlanDay> rows, CancellationToken ct = default)
    {
        // One transaction: an interrupted write leaves nothing, so the job sees no recorded day and tries again.
        await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    foreach (var r in rows)
                        await conn.ExecuteAsync(
                                new CommandDefinition(
                                    "INSERT INTO quota_plan_days (day, consumer_key, planned_calls, observed_calls, observed_charged) VALUES (@day, @key, @planned, @observed, @charged) "
                                        + "ON DUPLICATE KEY UPDATE planned_calls = VALUES(planned_calls), observed_calls = VALUES(observed_calls), observed_charged = VALUES(observed_charged)",
                                    new
                                    {
                                        day = r.Day.ToDateTime(TimeOnly.MinValue),
                                        key = r.ConsumerKey,
                                        planned = r.Planned,
                                        observed = r.Observed,
                                        charged = r.ObservedCharged,
                                    },
                                    tx,
                                    cancellationToken: ct
                                )
                            )
                            .ConfigureAwait(false);
                },
                ct
            )
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<QuotaPlanDay>> DayAsync(DateOnly day, CancellationToken ct = default) =>
        (
            await db.QueryAsync<DayRow>(
                    "SELECT day AS Day, consumer_key AS ConsumerKey, planned_calls AS Planned, observed_calls AS Observed, observed_charged AS Charged "
                        + "FROM quota_plan_days WHERE day = @day ORDER BY consumer_key",
                    new { day = day.ToDateTime(TimeOnly.MinValue) },
                    readOnly: true,
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(r => new QuotaPlanDay(DateOnly.FromDateTime(r.Day), r.ConsumerKey, r.Planned, r.Observed, r.Charged))
            .ToList();

    /// <summary>The totals of the last <paramref name="days"/> days, newest first.</summary>
    public async Task<IReadOnlyList<QuotaPlanDayTotal>> HistoryAsync(DateOnly today, int days, CancellationToken ct = default) =>
        (
            await db.QueryAsync<TotalRow>(
                    "SELECT day AS Day, SUM(planned_calls) AS Planned, COALESCE(SUM(observed_calls), 0) AS Observed, COALESCE(SUM(observed_charged), 0) AS Charged "
                        + "FROM quota_plan_days WHERE day >= @from GROUP BY day ORDER BY day DESC",
                    new { from = today.AddDays(-days).ToDateTime(TimeOnly.MinValue) },
                    readOnly: true,
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(r => new QuotaPlanDayTotal(DateOnly.FromDateTime(r.Day), r.Planned, (long)r.Observed, (long)r.Charged))
            .ToList();

    public async Task<int> PruneAsync(DateOnly before, CancellationToken ct = default)
    {
        var total = 0;
        int n;
        do
        {
            n = await db.ExecuteAsync("DELETE FROM quota_plan_days WHERE day < @before LIMIT 5000", new { before = before.ToDateTime(TimeOnly.MinValue) }, ct).ConfigureAwait(false);
            total += n;
        } while (n == 5000);
        return total;
    }

    private sealed class DayRow
    {
        public DateTime Day { get; set; }
        public string ConsumerKey { get; set; } = "";
        public double Planned { get; set; }
        public int? Observed { get; set; }
        public int? Charged { get; set; }
    }

    private sealed class TotalRow
    {
        public DateTime Day { get; set; }
        public double Planned { get; set; }
        public decimal Observed { get; set; }
        public decimal Charged { get; set; }
    }
}
