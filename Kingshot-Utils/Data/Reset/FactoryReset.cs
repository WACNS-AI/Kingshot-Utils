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
/// </summary>
public sealed class FactoryReset(IMySqlDb db, IHostApplicationLifetime lifetime, ILogger<FactoryReset>? logger = null) : IFactoryReset
{
    /// <summary>The migration that creates the two tables a factory reset keeps (0021_player_removals).</summary>
    public const int PrivacyMigrationVersion = 21;

    /// <summary>Tables a factory reset never drops. <c>schema_migrations</c> stays so the runner knows what is left to apply.</summary>
    public static readonly IReadOnlyList<string> Kept = ["player_removals", "player_removal_requests", "schema_migrations"];

    public async Task RunAsync(string actor, CancellationToken ct = default)
    {
        logger?.LogWarning("Factory reset started by {Actor}", actor);
        await using (var conn = await db.OpenAsync(false, ct))
        {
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
                        "DELETE FROM schema_migrations WHERE version <> @keep",
                        new { keep = PrivacyMigrationVersion },
                        cancellationToken: ct
                    )
                );
            }
            finally
            {
                await conn.ExecuteAsync("SET FOREIGN_KEY_CHECKS = 1");
            }
        }

        logger?.LogWarning("Factory reset by {Actor} done; stopping the site so it restarts on a fresh database", actor);
        lifetime.StopApplication();
    }
}
