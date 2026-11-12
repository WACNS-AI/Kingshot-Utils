using MySqlConnector;

namespace Kingshot_Utils.Data;

public interface IMySqlDb
{
    /// <summary>Runs a write in a transaction (with deadlock/lock-wait retry). Returns rows affected.</summary>
    Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default);

    Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default);

    Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default);

    Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default);

    /// <summary>Runs <paramref name="work"/> in a transaction; the whole delegate is retried on deadlock/lock-wait timeout.</summary>
    Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default);

    /// <summary>Opens a connection for backup and special cases. The caller disposes it.</summary>
    Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default);
}
