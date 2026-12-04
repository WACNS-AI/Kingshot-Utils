using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Data;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Access;

public class IpBlockListLoadTests
{
    /// <summary>Counts the block-list queries; each one waits until the test releases it, then fails (a database that is down).</summary>
    private sealed class GatedDb : IMySqlDb
    {
        public int Queries;

        public TaskCompletionSource Release { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        )
        {
            Interlocked.Increment(ref Queries);
            await Release.Task;
            throw new InvalidOperationException("the database went away");
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Requests_queued_behind_a_failing_load_do_not_each_query_the_database()
    {
        var db = new GatedDb();
        var list = new IpBlockList(db, new FakeTimeProvider(DateTimeOffset.UtcNow));

        // The first request holds the load gate and is blocked inside its query.
        var first = list.TryEnsureLoadedAsync();
        var queued = Enumerable.Range(0, 5).Select(_ => list.TryEnsureLoadedAsync()).ToArray();
        db.Release.SetResult();

        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        foreach (var request in queued)
            Assert.False(await request);
        Assert.Equal(1, db.Queries);
    }

    [Fact]
    public async Task The_list_is_queried_again_only_after_the_retry_window()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var db = new GatedDb();
        var list = new IpBlockList(db, clock);
        db.Release.SetResult();
        await Assert.ThrowsAsync<InvalidOperationException>(() => list.TryEnsureLoadedAsync());

        clock.Advance(IpBlockList.LoadRetryAfterFailure - TimeSpan.FromMilliseconds(1));
        Assert.False(await list.TryEnsureLoadedAsync());
        Assert.Equal(1, db.Queries);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => list.TryEnsureLoadedAsync());
        Assert.Equal(2, db.Queries);
    }
}
