using Kingshot_Utils.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Data;

public class StartupDatabaseWaitTests
{
    /// <summary>Refuses the first <paramref name="failures"/> opens, as MySQL does while it is still starting.</summary>
    private sealed class StartingDb(int failures) : IMySqlDb
    {
        public int Opens;

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default)
        {
            if (++Opens <= failures)
                throw new InvalidOperationException("Unable to connect to any of the specified MySQL hosts.");
            return Task.FromResult(new MySqlConnection());
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static (FakeTimeProvider Time, List<TimeSpan> Pauses, Func<TimeSpan, CancellationToken, Task> Delay) Clock()
    {
        var time = new FakeTimeProvider();
        var pauses = new List<TimeSpan>();
        return (
            time,
            pauses,
            (pause, _) =>
            {
                pauses.Add(pause);
                time.Advance(pause);
                return Task.CompletedTask;
            }
        );
    }

    [Fact]
    public async Task A_database_that_is_up_needs_no_wait()
    {
        var db = new StartingDb(0);
        var (time, pauses, delay) = Clock();

        var failed = await StartupDatabaseWait.WaitAsync(db, TimeSpan.FromMinutes(3), null, time, delay);

        Assert.Equal(0, failed);
        Assert.Empty(pauses);
    }

    [Fact]
    public async Task Waits_with_a_growing_pause_until_the_database_answers()
    {
        var db = new StartingDb(5);
        var (time, pauses, delay) = Clock();

        var failed = await StartupDatabaseWait.WaitAsync(db, TimeSpan.FromMinutes(3), null, time, delay);

        Assert.Equal(5, failed);
        Assert.Equal(6, db.Opens);
        Assert.Equal([1, 2, 4, 8, 10], pauses.Select(p => (int)p.TotalSeconds));
    }

    [Fact]
    public async Task Gives_up_with_the_last_error_when_the_budget_runs_out()
    {
        var db = new StartingDb(int.MaxValue);
        var (time, pauses, delay) = Clock();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartupDatabaseWait.WaitAsync(db, TimeSpan.FromSeconds(30), null, time, delay)
        );

        Assert.Equal(30, pauses.Sum(p => p.TotalSeconds)); // the last pause is cut to the time left, never past the budget
    }

    [Fact]
    public async Task A_zero_budget_tries_once()
    {
        var db = new StartingDb(int.MaxValue);
        var (time, pauses, delay) = Clock();

        await Assert.ThrowsAsync<InvalidOperationException>(() => StartupDatabaseWait.WaitAsync(db, TimeSpan.Zero, null, time, delay));

        Assert.Equal(1, db.Opens);
        Assert.Empty(pauses);
    }

    [Fact]
    public async Task Cancellation_stops_the_wait_at_once()
    {
        using var cts = new CancellationTokenSource();
        var db = new StartingDb(int.MaxValue);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StartupDatabaseWait.WaitAsync(db, TimeSpan.FromMinutes(3), null, ct: cts.Token, delay: (_, ct) => Task.FromCanceled(ct))
        );
    }

    [Theory]
    [InlineData(null, 180)]
    [InlineData("45", 45)]
    [InlineData("0", 0)]
    [InlineData("-5", 180)]
    public void The_budget_comes_from_configuration(string? value, double expectedSeconds)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { [StartupDatabaseWait.ConfigKey] = value })
            .Build();

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), StartupDatabaseWait.MaxWaitFrom(config));
    }
}
