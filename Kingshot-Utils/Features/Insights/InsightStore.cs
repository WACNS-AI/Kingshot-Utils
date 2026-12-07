using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Insights;

/// <summary>One player's newest stored row inside a kingdom sample window.</summary>
public sealed record SamplePlayer(long Uid, long? GovernorId, string? Name, long? AllianceAid, long? Power, long? Kills);

/// <summary>One player day, read by kingdom for the baseline job.</summary>
public sealed record KingdomPlayerDay(long Uid, long? GovernorId, DateOnly Day, long? Power, long? Kills);

public sealed record AllianceListing(long Aid, string Tag, string? Name, long? Power, int? MemberCount, DateOnly Day);

public sealed record AllianceDayRow(long Aid, DateOnly Day, long? Power, int? MemberCount);

public sealed record KingdomDayRow(int Kid, DateOnly Day, long? Power, long? PlayerCount);

/// <summary>All SQL of the insight engine: the baseline table, kingdom-wide snapshot reads and the job's day marker.</summary>
public sealed class InsightStore(IMySqlDb db)
{
    private const string LastDayName = "insight.baseline.lastDay";

    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Day(DateTime d) => DateOnly.FromDateTime(d);

    private sealed class SampleRow
    {
        public long Uid { get; set; }
        public long? GovernorId { get; set; }
        public string? Name { get; set; }
        public long? AllianceAid { get; set; }
        public long? Power { get; set; }
        public long? Kills { get; set; }
    }

    /// <summary>
    /// Each player's newest row in this kingdom since <paramref name="from"/> (the percentile sample, §5.4). Uses
    /// <c>ix_player_snapshots_kid_day</c>. A player who left the kingdom inside the window still counts at their last row here.
    /// </summary>
    public async Task<IReadOnlyList<SamplePlayer>> KingdomSampleAsync(int kid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<SampleRow>(
            "SELECT s.uid AS Uid, s.governor_id AS GovernorId, s.nick_name AS Name, s.alliance_aid AS AllianceAid, s.power AS Power, s.kills AS Kills "
                + "FROM player_snapshots s JOIN (SELECT uid, MAX(day) AS day FROM player_snapshots WHERE kid = @kid AND day >= @from GROUP BY uid) m "
                + "ON m.uid = s.uid AND m.day = s.day ORDER BY s.uid",
            new { kid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new SamplePlayer(r.Uid, r.GovernorId, r.Name, r.AllianceAid, r.Power, r.Kills)).ToList();
    }

    private sealed class PlayerDayRow
    {
        public long Uid { get; set; }
        public long? GovernorId { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public long? Kills { get; set; }
    }

    /// <summary>Every stored player day of a kingdom since <paramref name="from"/>, by uid then day (the baseline job's one query per kingdom).</summary>
    public async Task<IReadOnlyList<KingdomPlayerDay>> KingdomPlayerDaysAsync(int kid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<PlayerDayRow>(
            "SELECT uid AS Uid, governor_id AS GovernorId, day AS Day, power AS Power, kills AS Kills FROM player_snapshots WHERE kid = @kid AND day >= @from ORDER BY uid, day",
            new { kid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new KingdomPlayerDay(r.Uid, r.GovernorId, Day(r.Day), r.Power, r.Kills)).ToList();
    }

    private sealed class AllianceListRow
    {
        public long Aid { get; set; }
        public string Tag { get; set; } = "";
        public string? Name { get; set; }
        public long? Power { get; set; }
        public int? MemberCount { get; set; }
        public DateTime Day { get; set; }
    }

    /// <summary>Each alliance of the kingdom at its newest row since <paramref name="from"/>.</summary>
    public async Task<IReadOnlyList<AllianceListing>> KingdomAlliancesAsync(int kid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<AllianceListRow>(
            "SELECT s.aid AS Aid, s.tag AS Tag, s.name AS Name, s.power AS Power, s.member_count AS MemberCount, s.day AS Day "
                + "FROM alliance_snapshots s JOIN (SELECT aid, MAX(day) AS day FROM alliance_snapshots WHERE kid = @kid AND day >= @from GROUP BY aid) m "
                + "ON m.aid = s.aid AND m.day = s.day ORDER BY s.aid",
            new { kid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new AllianceListing(r.Aid, r.Tag, r.Name, r.Power, r.MemberCount, Day(r.Day))).ToList();
    }

    private sealed class AllianceDayDbRow
    {
        public long Aid { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public int? MemberCount { get; set; }
    }

    /// <summary>Every stored alliance day of a kingdom since <paramref name="from"/>, by aid then day.</summary>
    public async Task<IReadOnlyList<AllianceDayRow>> KingdomAllianceDaysAsync(int kid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<AllianceDayDbRow>(
            "SELECT aid AS Aid, day AS Day, power AS Power, member_count AS MemberCount FROM alliance_snapshots WHERE kid = @kid AND day >= @from ORDER BY aid, day",
            new { kid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new AllianceDayRow(r.Aid, Day(r.Day), r.Power, r.MemberCount)).ToList();
    }

    private sealed class KingdomDbRow
    {
        public int Kid { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public long? PlayerCount { get; set; }
    }

    /// <summary>Every stored kingdom day since <paramref name="from"/>, by kid then day (the all-kingdoms median).</summary>
    public async Task<IReadOnlyList<KingdomDayRow>> AllKingdomDaysAsync(DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<KingdomDbRow>(
            "SELECT kid AS Kid, day AS Day, power AS Power, player_count AS PlayerCount FROM kingdom_snapshots WHERE day >= @from ORDER BY kid, day",
            new { from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new KingdomDayRow(r.Kid, Day(r.Day), r.Power, r.PlayerCount)).ToList();
    }

    /// <summary>Kingdoms with at least one stored player or kingdom snapshot day since <paramref name="since"/>.</summary>
    public Task<IReadOnlyList<int>> KingdomsWithSnapshotsAsync(DateOnly since, CancellationToken ct) =>
        db.QueryAsync<int>(
            "SELECT kid FROM player_snapshots WHERE day >= @since AND kid IS NOT NULL UNION SELECT kid FROM kingdom_snapshots WHERE day >= @since ORDER BY kid",
            new { since = At(since) },
            readOnly: true,
            ct: ct
        );

    // ---- baselines ---------------------------------------------------------------------------------------------------

    private sealed class BaselineDbRow
    {
        public int Kid { get; set; }
        public string EntityKind { get; set; } = "";
        public string Metric { get; set; } = "";
        public DateTime Day { get; set; }
        public int WindowDays { get; set; }
        public int SampleCount { get; set; }
        public int? GrowthSampleCount { get; set; }
        public long? PlayerCount { get; set; }
        public double? MedianGrowthPct { get; set; }
        public double? P10GrowthPct { get; set; }
        public double? P90GrowthPct { get; set; }
        public string? ValueQuantiles { get; set; }
    }

    private const string BaselineColumns =
        "kid AS Kid, entity_kind AS EntityKind, metric AS Metric, day AS Day, window_days AS WindowDays, sample_count AS SampleCount, growth_sample_count AS GrowthSampleCount, "
        + "player_count AS PlayerCount, median_growth_pct AS MedianGrowthPct, p10_growth_pct AS P10GrowthPct, p90_growth_pct AS P90GrowthPct, "
        + "CAST(value_quantiles AS CHAR) AS ValueQuantiles";

    /// <summary>The newest baseline row of this key on or after <paramref name="notBefore"/>, or null.</summary>
    public async Task<BaselineRow?> BaselineAsync(int kid, EntityKind kind, string metric, int windowDays, DateOnly notBefore, CancellationToken ct)
    {
        var rows = await db.QueryAsync<BaselineDbRow>(
            $"SELECT {BaselineColumns} FROM insight_baselines WHERE kid = @kid AND entity_kind = @kind AND metric = @metric AND window_days = @windowDays "
                + "AND day >= @notBefore ORDER BY day DESC LIMIT 1",
            new
            {
                kid,
                kind = KindName(kind),
                metric,
                windowDays,
                notBefore = At(notBefore),
            },
            readOnly: true,
            ct: ct
        );
        return rows.Count == 0 ? null : ToRow(rows[0]);
    }

    private static BaselineRow ToRow(BaselineDbRow r) =>
        new(
            r.Kid,
            ParseKind(r.EntityKind),
            r.Metric,
            Day(r.Day),
            r.WindowDays,
            r.SampleCount,
            r.PlayerCount,
            r.MedianGrowthPct,
            r.P10GrowthPct,
            r.P90GrowthPct,
            string.IsNullOrEmpty(r.ValueQuantiles) ? null : JsonSerializer.Deserialize<double[]>(r.ValueQuantiles),
            r.GrowthSampleCount
        );

    public static string KindName(EntityKind kind) => kind.ToString().ToLowerInvariant();

    private static EntityKind ParseKind(string s) => Enum.Parse<EntityKind>(s, ignoreCase: true);

    /// <summary>Inserts or replaces the rows of one kingdom and day.</summary>
    public async Task UpsertBaselinesAsync(IReadOnlyList<BaselineRow> rows, DateTime computedUtc, CancellationToken ct)
    {
        foreach (var r in rows)
        {
            await db.ExecuteAsync(
                """
                INSERT INTO insight_baselines (kid, entity_kind, metric, day, window_days, sample_count, growth_sample_count, player_count,
                    median_growth_pct, p10_growth_pct, p90_growth_pct, value_quantiles, computed_utc)
                VALUES (@kid, @kind, @metric, @day, @windowDays, @sampleCount, @growthSamples, @playerCount, @median, @p10, @p90, @quantiles, @computedUtc) AS new
                ON DUPLICATE KEY UPDATE sample_count = new.sample_count, growth_sample_count = new.growth_sample_count, player_count = new.player_count,
                    median_growth_pct = new.median_growth_pct, p10_growth_pct = new.p10_growth_pct, p90_growth_pct = new.p90_growth_pct,
                    value_quantiles = new.value_quantiles, computed_utc = new.computed_utc
                """,
                new
                {
                    kid = r.Kid,
                    kind = KindName(r.Kind),
                    metric = r.Metric,
                    day = At(r.Day),
                    windowDays = r.WindowDays,
                    sampleCount = r.SampleCount,
                    growthSamples = r.GrowthSampleCount,
                    playerCount = r.PlayerCount,
                    median = r.MedianGrowthPct,
                    p10 = r.P10GrowthPct,
                    p90 = r.P90GrowthPct,
                    quantiles = r.Quantiles is null ? null : JsonSerializer.Serialize(r.Quantiles.Select(Round)),
                    computedUtc,
                },
                ct
            );
        }
    }

    private static double Round(double v) => Math.Round(v, 2);

    /// <summary>Deletes baseline rows older than <paramref name="before"/>; returns how many.</summary>
    public Task<int> PruneBaselinesAsync(DateOnly before, CancellationToken ct) =>
        db.ExecuteAsync("DELETE FROM insight_baselines WHERE day < @before", new { before = At(before) }, ct);

    // ---- the job's day marker ----------------------------------------------------------------------------------------

    public async Task<DateOnly?> LastJobDayAsync(CancellationToken ct)
    {
        var value = await db.QuerySingleOrDefaultAsync<string>("SELECT value FROM crawl_state WHERE name = @name", new { name = LastDayName }, ct: ct);
        return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    public Task SetLastJobDayAsync(DateOnly day, DateTimeOffset now, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO crawl_state (name, value, updated_utc) VALUES (@name, @value, @now) AS new "
                + "ON DUPLICATE KEY UPDATE value = new.value, updated_utc = new.updated_utc",
            new
            {
                name = LastDayName,
                value = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                now = now.UtcDateTime,
            },
            ct
        );
}
