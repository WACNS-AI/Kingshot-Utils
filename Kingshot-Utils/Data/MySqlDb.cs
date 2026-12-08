using Dapper;
using MySqlConnector;

namespace Kingshot_Utils.Data;

public sealed class MySqlDb : IMySqlDb
{
    private const int MaxAttempts = 3;
    private const int BackoffMilliseconds = 150;

    private readonly DbOptions _options;
    private readonly Func<Exception, bool> _isTransient;

    static MySqlDb()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public MySqlDb(DbOptions options)
        : this(options, IsDeadlockOrLockWait) { }

    // Seam for tests: lets them simulate transient failures without crafting a MySqlException.
    internal MySqlDb(DbOptions options, Func<Exception, bool> isTransient)
    {
        _options = options;
        _isTransient = isTransient;
    }

    internal static bool IsDeadlockOrLockWait(Exception ex) =>
        ex is MySqlException { ErrorCode: MySqlErrorCode.LockDeadlock or MySqlErrorCode.LockWaitTimeout };

    public async Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
    {
        var affected = 0;
        await InTransactionAsync(
            async (conn, tx) => affected = await conn.ExecuteAsync(new CommandDefinition(sql, param, tx, cancellationToken: ct)),
            ct
        );
        return affected;
    }

    public async Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        T? result = default;
        await InTransactionAsync(
            async (conn, tx) => result = await conn.ExecuteScalarAsync<T>(new CommandDefinition(sql, param, tx, cancellationToken: ct)),
            ct
        );
        return result;
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        object? param = null,
        bool readOnly = false,
        CancellationToken ct = default
    )
    {
        await using var conn = await OpenAsync(readOnly, ct);
        var rows = await conn.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        object? param = null,
        bool readOnly = false,
        CancellationToken ct = default
    )
    {
        await using var conn = await OpenAsync(readOnly, ct);
        return await conn.QuerySingleOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct));
    }

    public async Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var conn = await OpenAsync(false, ct);
                await using var tx = await conn.BeginTransactionAsync(ct);
                await work(conn, tx);
                await tx.CommitAsync(ct);
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts && _isTransient(ex))
            {
                await Task.Delay(BackoffMilliseconds * attempt, ct);
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> PoolStarted = new(StringComparer.Ordinal);

    public async Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default)
    {
        var cs = (DbLane.Now, readOnly) switch
        {
            (DbLaneKind.Background, _) => _options.BackgroundConnectionString ?? _options.ConnectionString,
            (_, true) => _options.ReadOnlyConnectionString ?? _options.ConnectionString,
            _ => _options.ConnectionString,
        };
        var conn = new MySqlConnection(cs);
        try
        {
            if (PoolStarted.ContainsKey(cs))
            {
                await conn.OpenAsync(ct);
            }
            else
            {
                // The first open of a connection string creates its pool, whose idle reaper runs for the life of the process on the
                // ExecutionContext it was created in. Without this, that context (with its AsyncLocals: the request, the host being
                // built, a test site) would stay reachable for good. The first open runs with the flow suppressed instead.
                Task first;
                using (ExecutionContext.SuppressFlow())
                    first = Task.Run(() => conn.OpenAsync(ct), ct);
                await first;
                PoolStarted.TryAdd(cs, 0);
            }
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }
}
