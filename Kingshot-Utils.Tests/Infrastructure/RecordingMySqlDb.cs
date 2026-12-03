using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Delegates every call to an inner <see cref="IMySqlDb"/> and keeps the SQL of each statement, in order. Safe for concurrent
/// writers (background jobs share the database); <see cref="Statements"/> returns a snapshot.
/// </summary>
public sealed class RecordingMySqlDb(IMySqlDb inner) : IMySqlDb
{
    private readonly object _gate = new();
    private readonly List<string> _statements = [];

    public IReadOnlyList<string> Statements
    {
        get
        {
            lock (_gate)
                return _statements.ToArray();
        }
    }

    private void Record(string sql)
    {
        lock (_gate)
            _statements.Add(sql);
    }

    public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
    {
        Record(sql);
        return inner.ExecuteAsync(sql, param, ct);
    }

    public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        Record(sql);
        return inner.ExecuteScalarAsync<T>(sql, param, ct);
    }

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        Record(sql);
        return inner.QueryAsync<T>(sql, param, readOnly, ct);
    }

    public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        Record(sql);
        return inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);
    }

    public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
        inner.InTransactionAsync(work, ct);

    public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
}
