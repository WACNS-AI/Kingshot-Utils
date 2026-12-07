using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.History;

/// <summary>A failing history query leaves the alliance page's extras out (not available, ordinary quiet link) instead of failing the page.</summary>
public class AllianceHeroHistoryTests
{
    private sealed class ThrowingDb : IMySqlDb
    {
        private static Exception Boom() => new InvalidOperationException("history is down");

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw Boom();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw Boom();

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) => throw Boom();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) => throw Boom();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw Boom();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw Boom();
    }

    private sealed class MemorySettings(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static HistoryService Service()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var db = new ThrowingDb();
        var settings = new MemorySettings(new SiteSettings { QuietMembersAnyAlliance = true });
        return new HistoryService(new HistoryStore(db), new WatchlistStore(db, time), settings, time);
    }

    [Fact]
    public async Task A_failing_history_query_gives_no_change_and_no_quiet_count()
    {
        var hero = await Service().AllianceHeroAsync(1241, "NAM", 125000066, withQuiet: true, CancellationToken.None);

        Assert.Null(hero.Change7d);
        Assert.Null(hero.QuietCount);
    }

    [Fact]
    public async Task Cancellation_still_passes_through()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var service = new HistoryService(
            new HistoryStore(new CancelDb()),
            new WatchlistStore(new CancelDb(), TimeProvider.System),
            new MemorySettings(new SiteSettings()),
            TimeProvider.System
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.AllianceHeroAsync(1241, "NAM", 1, false, cts.Token));
    }

    private sealed class CancelDb : IMySqlDb
    {
        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new OperationCanceledException();
    }
}
