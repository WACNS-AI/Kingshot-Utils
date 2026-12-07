using Dapper;

namespace Kingshot_Utils.Data.Reset;

/// <summary>The factory reset as the admin page sees it, so a test can swap in a recorder instead of dropping its database.</summary>
public interface IFactoryReset
{
    Task RunAsync(string actor, CancellationToken ct = default);
}

/// <summary>
/// The owner's factory reset: drops every table and view except the player-removal list (a privacy promise: wiping it would
/// let the crawler bring removed players back) and forgets every applied migration except the one that made that list, then
/// stops the app. The host restarts it, <see cref="MigrationRunner"/> rebuilds the schema and its seeded rows, and the owner
/// signs in with the break-glass password.
/// The reset is resumable: it first writes a marker row, and <see cref="FinishPendingAsync"/> runs at every start, so a reset
/// that dies partway is finished by the next boot instead of leaving migration rows for tables that are gone.
/// </summary>
public sealed class FactoryReset(IMySqlDb db, IHostApplicationLifetime lifetime, ILogger<FactoryReset>? logger = null) : IFactoryReset
{
    /// <summary>The migration that creates the two tables a factory reset keeps (0021_player_removals).</summary>
    public const int PrivacyMigrationVersion = 21;

    /// <summary>
    /// Migrations whose rows a factory reset keeps: every migration that creates or alters only the kept tables. Their changes
    /// survive the reset with the tables, so running them again on the next start would fail (for example "Duplicate column").
    /// </summary>
    public static readonly IReadOnlyList<int> KeptMigrationVersions = [PrivacyMigrationVersion, 58];

    /// <summary>
    /// The row in <c>schema_migrations</c> that says a factory reset has begun and not yet finished. Version 0 can never be a real
    /// migration (they start at 1) and <see cref="MigrationRunner"/> only acts on the versions it ships, so it ignores this row.
    /// </summary>
    public const int PendingMarkerVersion = 0;

    private const string PendingMarkerName = "factory_reset_pending";

    /// <summary>Tables a factory reset never drops. <c>schema_migrations</c> stays so the runner knows what is left to apply.</summary>
    public static readonly IReadOnlyList<string> Kept = ["player_removals", "player_removal_requests", "schema_migrations"];

    public async Task RunAsync(string actor, CancellationToken ct = default)
    {
        logger?.LogWarning("Factory reset started by {Actor}", actor);
        // First, before anything is dropped: if the process dies from here on, the next start sees the marker and finishes the job.
        await db.ExecuteAsync(
            "INSERT INTO schema_migrations (version, name, applied_utc) VALUES (@v, @n, UTC_TIMESTAMP(6)) "
                + "ON DUPLICATE KEY UPDATE name = VALUES(name)",
            new { v = PendingMarkerVersion, n = PendingMarkerName },
            ct
        );
        await FinishPendingAsync(db, logger, ct);

        logger?.LogWarning("Factory reset by {Actor} done; stopping the site so it restarts on a fresh database", actor);
        lifetime.StopApplication();
    }

    /// <summary>
    /// Finishes a factory reset that was started but not completed (also used by the reset itself). Safe on every boot: with no
    /// marker, or no <c>schema_migrations</c> table yet (a brand-new database), it does nothing. The marker is deleted last, so a
    /// failure leaves it in place and the next start tries again.
    /// </summary>
    /// <returns>True when a pending reset was finished.</returns>
    public static async Task<bool> FinishPendingAsync(IMySqlDb db, ILogger? logger = null, CancellationToken ct = default)
    {
        using var lane = DbLane.UseBackground(); // the finish can drop many tables: background pool and timeout
        await using var conn = await db.OpenAsync(false, ct);
        var hasTable = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'schema_migrations'",
                cancellationToken: ct
            )
        );
        if (hasTable == 0)
            return false;
        var pending = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*) FROM schema_migrations WHERE version = @v",
                new { v = PendingMarkerVersion },
                cancellationToken: ct
            )
        );
        if (pending == 0)
            return false;

        logger?.LogWarning("A factory reset is pending (started earlier, not finished); finishing it before migrations run");
        var objects = (
            await conn.QueryAsync<(string Name, string Type)>(
                new CommandDefinition(
                    "SELECT TABLE_NAME AS Name, TABLE_TYPE AS Type FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()",
                    cancellationToken: ct
                )
            )
        ).ToList();
        await conn.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS = 0", cancellationToken: ct));
        try
        {
            // Views first: a view can read a table that is about to go.
            foreach (var view in objects.Where(o => o.Type == "VIEW"))
                await conn.ExecuteAsync(new CommandDefinition($"DROP VIEW IF EXISTS `{view.Name}`", cancellationToken: ct));
            foreach (var table in objects.Where(o => o.Type != "VIEW" && !Kept.Contains(o.Name, StringComparer.OrdinalIgnoreCase)))
                await conn.ExecuteAsync(new CommandDefinition($"DROP TABLE IF EXISTS `{table.Name}`", cancellationToken: ct));
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM schema_migrations WHERE version NOT IN @keep AND version <> @marker",
                    new { keep = KeptMigrationVersions, marker = PendingMarkerVersion },
                    cancellationToken: ct
                )
            );
            // Last: until this row is gone, the next start finishes the job again.
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM schema_migrations WHERE version = @marker",
                    new { marker = PendingMarkerVersion },
                    cancellationToken: ct
                )
            );
        }
        finally
        {
            if (conn.State == System.Data.ConnectionState.Open)
                await conn.ExecuteAsync("SET FOREIGN_KEY_CHECKS = 1");
        }

        logger?.LogWarning("Pending factory reset finished; migrations will now rebuild the database");
        return true;
    }
}
