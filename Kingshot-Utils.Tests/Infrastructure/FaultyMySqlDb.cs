using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Delegates to an inner <see cref="IMySqlDb"/> but throws <see cref="Fault"/> for any statement the predicate picks
/// (only while it is switched on), so a test can make one query of a job fail and nothing else.
/// </summary>
public sealed class FaultyMySqlDb(IMySqlDb inner, Func<string, bool> fails) : IMySqlDb
{
    public bool Broken { get; set; } = true;

    public Exception Fault { get; set; } = new InvalidOperationException("the database went away");

    private bool Hit(string sql) => Broken && fails(sql);

    public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
        Hit(sql) ? Task.FromException<int>(Fault) : inner.ExecuteAsync(sql, param, ct);

    public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
        Hit(sql) ? Task.FromException<T?>(Fault) : inner.ExecuteScalarAsync<T>(sql, param, ct);

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
        Hit(sql) ? Task.FromException<IReadOnlyList<T>>(Fault) : inner.QueryAsync<T>(sql, param, readOnly, ct);

    public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
        Hit(sql) ? Task.FromException<T?>(Fault) : inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);

    public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
        inner.InTransactionAsync(work, ct);

    /// <summary>When set, <see cref="OpenAsync"/> throws <see cref="Fault"/> (a caller that opens its own connection fails).</summary>
    public bool FailOpen { get; set; }

    public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) =>
        FailOpen ? Task.FromException<MySqlConnection>(Fault) : inner.OpenAsync(readOnly, ct);
}
