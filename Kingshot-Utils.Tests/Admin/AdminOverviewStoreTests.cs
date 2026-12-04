using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminOverviewStoreTests
{
    private static async Task SeedClaimsAsync(IMySqlDb db, params string[] statuses)
    {
        await db.ExecuteAsync(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Claimant', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
        for (var i = 0; i < statuses.Length; i++)
            await db.ExecuteAsync(
                """
                INSERT INTO governor_claims (governor_id, claimant_user_id, code, screenshot_type, status, created_utc)
                VALUES (@governorId, (SELECT MIN(id) FROM users), 'ABC123', 'image/png', @status, UTC_TIMESTAMP(6))
                """,
                new { governorId = $"{100 + i}", status = statuses[i] }
            );
    }

    private static async Task SeedCodesAsync(IMySqlDb db, params string[] statuses)
    {
        for (var i = 0; i < statuses.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES (@code, @status, UTC_TIMESTAMP(6), 'owner')",
                new { code = $"CODE{i}", status = statuses[i] }
            );
    }

    private static async Task SeedErrorsAsync(IMySqlDb db, int count, TimeSpan age)
    {
        var at = TimeProvider.System.GetUtcNow().UtcDateTime - age;
        for (var i = 0; i < count; i++)
            await db.ExecuteAsync(
                "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) VALUES (@at, @trace, 'test', 'Test', 'm', '')",
                new { at, trace = $"{i:D32}" }
            );
    }

    [Fact]
    public async Task Open_claims_are_counted_by_status()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedClaimsAsync(db, "open", "open", "approved");
        var store = new AdminOverviewStore(db, TimeProvider.System);

        Assert.Equal(2, await store.OpenClaimCountAsync());
    }

    [Fact]
    public async Task Pending_codes_are_counted_by_status()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedCodesAsync(db, "pending", "pending", "pending", "active");
        var store = new AdminOverviewStore(db, TimeProvider.System);

        Assert.Equal(3, await store.PendingCodeCountAsync());
    }

    [Fact]
    public async Task Recent_errors_count_only_the_window()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedErrorsAsync(db, 5, TimeSpan.FromHours(1));
        await SeedErrorsAsync(db, 2, TimeSpan.FromHours(30));
        var store = new AdminOverviewStore(db, TimeProvider.System);

        Assert.Equal((5, false), await store.RecentErrorCountAsync(24));
        Assert.Equal((7, false), await store.RecentErrorCountAsync(48));
    }

    [Fact]
    public async Task Recent_errors_stop_counting_at_the_cap()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedErrorsAsync(db, AdminOverviewStore.CountCap + 5, TimeSpan.FromMinutes(5));
        var store = new AdminOverviewStore(db, TimeProvider.System);

        Assert.Equal((AdminOverviewStore.CountCap, true), await store.RecentErrorCountAsync(24));
    }

    [Fact]
    public async Task Ping_is_true_when_the_database_answers()
    {
        using var f = new SiteFactory();
        var store = new AdminOverviewStore(f.Services.GetRequiredService<IMySqlDb>(), TimeProvider.System);

        Assert.True(await store.PingAsync());
    }

    [Fact]
    public async Task Overview_queries_are_bounded()
    {
        using var f = new SiteFactory();
        var recording = new RecordingMySqlDb(f.Services.GetRequiredService<IMySqlDb>());
        var store = new AdminOverviewStore(recording, TimeProvider.System);

        await store.OpenClaimCountAsync();
        await store.PendingCodeCountAsync();
        await store.RecentErrorCountAsync(24);
        await store.PingAsync();

        Assert.Equal(4, recording.Statements.Count);
        foreach (var sql in recording.Statements)
        {
            Assert.Matches(new Regex(@"COUNT\(\*\)|SELECT 1"), sql);
            Assert.DoesNotMatch(new Regex(@"\bGROUP BY\b|information_schema|\bJOIN\b"), sql);
        }

        var errors = recording.Statements.Single(s => s.Contains("error_log", StringComparison.Ordinal));
        Assert.Contains("LIMIT @cap", errors, StringComparison.Ordinal);
        Assert.Contains("WHERE utc >=", errors, StringComparison.Ordinal);
    }
}
