using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Paging;

/// <summary>
/// The keyset reads never sort: EXPLAIN shows an index range with no filesort for each list's (time, id) order, both
/// ways. The index is forced because a near-empty test table would otherwise be read whole; what is proved is that the
/// key the migrations left can serve the order, with InnoDB's implicit primary-key suffix as the id tie-break.
/// </summary>
public sealed class KeysetIndexTests
{
    private sealed class Plan
    {
        public string? Key { get; set; }
        public string? Type { get; set; }
        public string? Extra { get; set; }
    }

    public static TheoryData<string, string, string, string> Lists =>
        new()
        {
            { "request_log", "ix_request_log_utc", "utc", "id" },
            { "error_log", "ix_error_log_utc", "utc", "id" },
            { "app_log", "ix_app_log_utc", "utc", "id" },
            { "site_requests", "ix_site_requests_utc", "utc", "id" },
            { "audit_log", "ix_audit_log_utc", "utc", "id" },
            { "gift_code_players", "ix_gift_code_players_created", "created_utc", "governor_id" },
        };

    private static async Task AssertServedAsync(IMySqlDb db, string sql, string expectedKey, string type = "index")
    {
        var plan = (await db.QueryAsync<Plan>("EXPLAIN " + sql)).Single();
        Assert.Equal(expectedKey, plan.Key);
        Assert.Contains(plan.Type, new[] { type, "range" });
        Assert.DoesNotContain("filesort", plan.Extra ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task A_time_led_key_serves_the_older_and_newer_reads(string table, string key, string utc, string id)
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var seek = $"({utc} < '2026-01-01 00:00:00.000000' OR ({utc} = '2026-01-01 00:00:00.000000' AND {id} < '5'))";
        await AssertServedAsync(db, $"SELECT {id} FROM {table} FORCE INDEX ({key}) WHERE {seek} ORDER BY {utc} DESC, {id} DESC LIMIT 4", key);
        var after = $"({utc} > '2026-01-01 00:00:00.000000' OR ({utc} = '2026-01-01 00:00:00.000000' AND {id} > '5'))";
        await AssertServedAsync(db, $"SELECT {id} FROM {table} FORCE INDEX ({key}) WHERE {after} ORDER BY {utc} ASC, {id} ASC LIMIT 4", key);
    }

    [Fact]
    public async Task With_rows_in_the_table_the_seek_is_a_range_scan()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) "
                + "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 900) "
                + "SELECT TIMESTAMPADD(SECOND, i, '2026-01-01'), LPAD(i, 32, '0'), 't', 'X', 'm', 'd' FROM n"
        );
        await db.ExecuteAsync("ANALYZE TABLE error_log");
        const string key = "ix_error_log_utc";
        await AssertServedAsync(
            db,
            $"SELECT id FROM error_log FORCE INDEX ({key}) WHERE (utc < '2026-01-01 00:10:00.000000' OR (utc = '2026-01-01 00:10:00.000000' AND id < 5)) ORDER BY utc DESC, id DESC LIMIT 4",
            key,
            "range"
        );
        await AssertServedAsync(
            db,
            $"SELECT id FROM error_log FORCE INDEX ({key}) WHERE (utc > '2026-01-01 00:10:00.000000' OR (utc = '2026-01-01 00:10:00.000000' AND id > 5)) ORDER BY utc ASC, id ASC LIMIT 4",
            key,
            "range"
        );
    }

    [Fact]
    public async Task The_claims_key_serves_one_code_and_status_in_order()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        const string key = "ix_gift_code_redemptions_claims";
        // No FORCE INDEX here: the key was added for this query, so the plan must be its own choice among the table's keys.
        await db.ExecuteAsync(
            "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) "
                + "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 900) "
                + "SELECT 1 + (i % 3), CONCAT('9', LPAD(i, 8, '0')), IF(i % 2 = 0, 'success', 'already'), UTC_TIMESTAMP(6), "
                + "TIMESTAMPADD(SECOND, i, '2026-01-01') FROM n"
        );
        await db.ExecuteAsync("ANALYZE TABLE gift_code_redemptions");
        var plan = (
            await db.QueryAsync<Plan>(
                "EXPLAIN SELECT r.governor_id FROM gift_code_redemptions r WHERE r.code_id = 1 AND r.status = 'success' "
                    + "AND (r.updated_utc < '2026-01-01 00:10:00.000000' OR (r.updated_utc = '2026-01-01 00:10:00.000000' AND r.governor_id < '900000500')) "
                    + "ORDER BY r.updated_utc DESC, r.governor_id DESC LIMIT 4"
            )
        ).Single();
        Assert.Equal(key, plan.Key);
        Assert.Equal("range", plan.Type);
        Assert.DoesNotContain("filesort", plan.Extra ?? "", StringComparison.OrdinalIgnoreCase);
    }
}
