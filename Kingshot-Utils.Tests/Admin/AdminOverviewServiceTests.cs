using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Admin;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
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
        var store = new AdminOverviewStore(new FailingClaimsDb(f.Services.GetRequiredService<IMySqlDb>()), TimeProvider.System);
        var service = new AdminOverviewService(
            store,
            f.Services.GetRequiredService<ApiKeyPool>(),
            f.Services.GetRequiredService<GiftRedeemService>(),
            f.Services.GetRequiredService<IRedeemExits>(),
            f.Services.GetRequiredService<CrawlerJob>(),
            f.Services.GetRequiredService<ISiteSettingsService>(),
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
    public async Task Statement_budget_is_four_store_queries_and_one_redeem_state_read()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMySqlDb>(sp => new RecordingMySqlDb(new MySqlDb(sp.GetRequiredService<DbOptions>())))
        );
        var db = (RecordingMySqlDb)f.Services.GetRequiredService<IMySqlDb>();
        // The key pool loads its keys once, on first use; that first load is not part of the Overview's own budget.
        await f.Services.GetRequiredService<ApiKeyPool>().EnsureLoadedAsync();
        db.Statements.Clear();
        using var scope = f.Services.CreateScope();

        var overview = await scope.ServiceProvider.GetRequiredService<AdminOverviewService>().GetAsync();

        Assert.True(db.Statements.Count <= 5, $"GetAsync issued {db.Statements.Count} statements");
        Assert.DoesNotContain(overview.Items, i => i.Level == AttentionLevel.Unknown);
    }
}
