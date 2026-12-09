using Dapper;
using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Jobs;

/// <summary>Whether this node should run the background jobs now. Several nodes may share one database; one leads.</summary>
public interface IJobLeadership
{
    Task<bool> IsLeaderAsync(CancellationToken ct);
}

/// <summary>
/// Leadership as a MySQL named lock held on one dedicated connection. MySQL releases the lock when that connection or
/// the node holding it dies, so another node takes over on its next tick. <c>Jobs:Enabled=false</c> opts a node out, and the
/// staging site (<c>Staging:Enabled=true</c>) never leads, whatever its copied data says.
/// A lost or broken connection is never leadership: the node drops it and tries to take the lock again next time.
/// </summary>
public sealed class MySqlJobLeadership(IMySqlDb db, IConfiguration config, ILogger<MySqlJobLeadership>? logger = null)
    : IJobLeadership,
        IAsyncDisposable
{
    // Named after the database, so test databases and other sites on the same server never compete for it.
    private const string LockExpr = "LEFT(CONCAT('jobs:', DATABASE()), 64)";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private MySqlConnection? _conn;

    /// <summary>The MySQL id of the connection holding the lock (tests kill it to simulate a lost node).</summary>
    internal int? LockConnectionId { get; private set; }

    public async Task<bool> IsLeaderAsync(CancellationToken ct)
    {
        if (!config.GetValue("Jobs:Enabled", true) || Kingshot_Utils.Staging.StagingMode.IsOn(config))
            return false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_conn is not null)
            {
                try
                {
                    var mine = await _conn
                        .ExecuteScalarAsync<long?>(
                            new CommandDefinition($"SELECT IS_USED_LOCK({LockExpr}) = CONNECTION_ID()", cancellationToken: ct)
                        )
                        .ConfigureAwait(false);
                    if (mine == 1)
                        return true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogInformation("The job lock connection was lost; trying to take the lock again");
                }

                await DropAsync().ConfigureAwait(false);
            }

            var conn = await db.OpenAsync(false, ct).ConfigureAwait(false);
            try
            {
                var got = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition($"SELECT GET_LOCK({LockExpr}, 0)", cancellationToken: ct)
                    )
                    .ConfigureAwait(false);
                if (got != 1)
                {
                    await conn.DisposeAsync().ConfigureAwait(false);
                    return false;
                }

                LockConnectionId = await conn.ExecuteScalarAsync<int>(
                        new CommandDefinition("SELECT CONNECTION_ID()", cancellationToken: ct)
                    )
                    .ConfigureAwait(false);
                _conn = conn;
                logger?.LogInformation("This node now runs the background jobs");
                return true;
            }
            catch
            {
                await conn.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Checking job leadership failed; this node skips the jobs for now");
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DropAsync()
    {
        if (_conn is not null)
        {
            // A pooled connection keeps its session (and the lock) after Dispose: release it explicitly first.
            try
            {
                await _conn.ExecuteAsync(new CommandDefinition($"DO RELEASE_LOCK({LockExpr})")).ConfigureAwait(false);
            }
            catch (Exception) { }

            try
            {
                await _conn.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception) { }
        }

        _conn = null;
        LockConnectionId = null;
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await DropAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
