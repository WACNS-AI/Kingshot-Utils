using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Admin;

public class AdminOverviewServiceTests
{
    private static readonly string[] Ids = ["claims", "codes", "keys", "accounts", "redeem", "proxies", "errors", "crawler", "database"];

    /// <summary>Fails the claims count and nothing else, so one check breaks while the rest of the Overview still runs.</summary>
    private sealed class FailingClaimsDb(IMySqlDb inner) : IMySqlDb
    {
        private static InvalidOperationException? Fault(string sql) =>
            sql.Contains("governor_claims", StringComparison.Ordinal) ? new InvalidOperationException("boom: claims table gone") : null;

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
            Fault(sql) is { } e ? Task.FromException<int>(e) : inner.ExecuteAsync(sql, param, ct);

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            Fault(sql) is { } e ? Task.FromException<T?>(e) : inner.ExecuteScalarAsync<T>(sql, param, ct);

        public Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => Fault(sql) is { } e ? Task.FromException<IReadOnlyList<T>>(e) : inner.QueryAsync<T>(sql, param, readOnly, ct);

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => Fault(sql) is { } e ? Task.FromException<T?>(e) : inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            inner.InTransactionAsync(work, ct);

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
    }

    [Fact]
    public async Task Failing_check_becomes_Unknown_not_an_error()
    {
        using var f = new SiteFactory();
        // The claims and codes tiles are the queue-off view; with the queue on they live in the Needs you card.
        f.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.enabled", "false", null).GetAwaiter().GetResult();
        var store = new AdminOverviewStore(new FailingClaimsDb(f.Services.GetRequiredService<IMySqlDb>()), TimeProvider.System);
        var service = new AdminOverviewService(
            store,
            f.Services.GetRequiredService<ApiKeyPool>(),
            f.Services.GetRequiredService<ApiKeyStore>(),
            f.Services.GetRequiredService<GiftRedeemService>(),
            f.Services.GetRequiredService<IRedeemExits>(),
            f.Services.GetRequiredService<CrawlerJob>(),
            f.Services.GetRequiredService<JobStatus>(),
            f.Services.GetRequiredService<ISiteSettingsService>(),
            f.Services.GetRequiredService<Kingshot_Utils.Features.AdminSite.INeedsYouService>(),
            f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>(),
            TimeProvider.System,
            NullLogger<AdminOverviewService>.Instance
        );

        var overview = await service.GetAsync();

        Assert.Equal(Ids, overview.Items.Select(i => i.Id));
        Assert.Equal(AttentionLevel.Unknown, overview.Items.Single(i => i.Id == "claims").Level);
        Assert.Equal(8, overview.Items.Count(i => i.Id != "claims" && i.Level != AttentionLevel.Unknown));
    }

    [Fact]
    public async Task Does_not_call_the_usage_endpoint()
    {
        var fake = new FakeMightPulseClient();
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
        using var scope = f.Services.CreateScope();

        await scope.ServiceProvider.GetRequiredService<AdminOverviewService>().GetAsync();

        Assert.Equal(0, fake.Usage.Calls);
    }

    [Fact]
    public async Task Rejected_key_and_its_account_appear_in_overview()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var store = sp.GetRequiredService<ApiKeyStore>();
        var accounts = sp.GetRequiredService<ApiKeyAccountStore>();
        var rejectedAccount = await accounts.CreateAsync("Rejected account");
        var rejectedGroup = await accounts.GroupKeyAsync(rejectedAccount);
        Assert.NotNull(rejectedGroup);
        var rejectedId = await store.AddAsync("rejected", "overview-rejected-key", accountGroup: rejectedGroup);
        await store.MarkInvalidAsync(rejectedId);
        var pool = sp.GetRequiredService<ApiKeyPool>();
        await pool.ReloadAsync();

        Assert.DoesNotContain(pool.Snapshot(), key => key.KeyId == rejectedId);
        var overview = await sp.GetRequiredService<AdminOverviewService>().GetAsync();

        Assert.Equal("Admin.Overview.Keys.Some", overview.Items.Single(item => item.Id == "keys").SummaryKey);
        Assert.Equal("Admin.Overview.Accounts.SomeDown", overview.Items.Single(item => item.Id == "accounts").SummaryKey);
    }

    /// <summary>Names the Overview statement a recorded SQL text belongs to.</summary>
    private static string Kind(string sql) =>
        sql switch
        {
            _ when sql.Contains("governor_claims", StringComparison.Ordinal) => "claims",
            _ when sql.Contains("gift_codes", StringComparison.Ordinal) => "codes",
            _ when sql.Contains("FROM api_keys", StringComparison.Ordinal) => "keys",
            _ when sql.Contains("gift_redeem_state", StringComparison.Ordinal) => "redeem",
            _ when sql.Contains("error_log", StringComparison.Ordinal) => "errors",
            _ when sql.Contains("job_status", StringComparison.Ordinal) => "jobs",
            "SELECT 1" => "database",
            _ => "unexpected: " + sql,
        };

    [Fact]
    public async Task Statement_budget_is_four_store_queries_one_key_inventory_one_redeem_state_read_and_one_job_report_read()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var settings = sp.GetRequiredService<ISiteSettingsService>();
        var pool = sp.GetRequiredService<ApiKeyPool>();
        await sp.GetRequiredService<ISettings>().SetAsync("admin.queue.enabled", "false", null);
        // Caches that fill on first use are warmed outside the recording window.
        await settings.GetAsync();
        await pool.EnsureLoadedAsync();

        // Only the Overview dependencies use this recorder; hosted services keep the real DB.
        var db = new RecordingMySqlDb(sp.GetRequiredService<IMySqlDb>());
        var exits = sp.GetRequiredService<IRedeemExits>();
        var service = new AdminOverviewService(
            new AdminOverviewStore(db, TimeProvider.System),
            pool,
            new ApiKeyStore(db, sp.GetRequiredService<ISecretProtector>(), NullLogger<ApiKeyStore>.Instance),
            new GiftRedeemService(
                db,
                sp.GetRequiredService<IGiftCodeRedeemer>(),
                exits,
                sp.GetRequiredService<Kingshot_Utils.Features.GiftCodes.GiftCodeStore>(),
                sp.GetRequiredService<IMightPulseClient>(),
                sp.GetRequiredService<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>(),
                sp.GetRequiredService<Kingshot_Utils.Features.Eligibility.IEligibility>(),
                settings,
                TimeProvider.System,
                NullLogger<GiftRedeemService>.Instance
            ),
            exits,
            sp.GetRequiredService<CrawlerJob>(),
            new JobStatus(db, TimeProvider.System),
            settings,
            sp.GetRequiredService<Kingshot_Utils.Features.AdminSite.INeedsYouService>(),
            sp.GetRequiredService<Kingshot_Utils.Settings.ISettings>(),
            TimeProvider.System,
            NullLogger<AdminOverviewService>.Instance
        );

        var overview = await service.GetAsync();

        Assert.Equal(["claims", "codes", "keys", "redeem", "errors", "database", "jobs"], db.Statements.Select(Kind));
        Assert.DoesNotContain(overview.Items, i => i.Level == AttentionLevel.Unknown);
    }
}
