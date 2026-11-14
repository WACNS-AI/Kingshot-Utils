using System.Text.RegularExpressions;
using Dapper;

namespace Kingshot_Utils.Data;

public sealed partial class MigrationRunner(IMySqlDb db, ILogger<MigrationRunner> log)
{
    // The lock guards one database, so it is named after it: other databases on the same server (test databases running
    // in parallel, a second site) never wait on it. MySQL lock names are at most 64 characters.
    private const string LockExpr = "LEFT(CONCAT('migrations:', DATABASE()), 64)";
    private const int LockTimeoutSeconds = 30;

    [GeneratedRegex(@"\.Data\.Migrations\.(?<version>\d{4})_(?<name>[^.]+)\.sql$")]
    private static partial Regex FileNamePattern();

    private sealed record Migration(int Version, string Stem, string Name, string Sql);

    /// <summary>Applies pending embedded migrations in version order and returns the stems applied (e.g. "0001_initial").</summary>
    public async Task<IReadOnlyList<string>> ApplyPendingAsync(CancellationToken ct)
    {
        var migrations = LoadEmbedded();

        // GET_LOCK is per connection, so the whole run uses one connection.
        await using var conn = await db.OpenAsync(false, ct);
        var got = await conn.ExecuteScalarAsync<int?>(
            new CommandDefinition($"SELECT GET_LOCK({LockExpr}, @timeout)", new { timeout = LockTimeoutSeconds }, cancellationToken: ct)
        );
        if (got != 1)
        {
            throw new InvalidOperationException($"Could not acquire the migration lock for this database within {LockTimeoutSeconds}s.");
        }

        try
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    CREATE TABLE IF NOT EXISTS schema_migrations (
                        version INT NOT NULL PRIMARY KEY,
                        name VARCHAR(200) NOT NULL,
                        applied_utc DATETIME(6) NOT NULL
                    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci
                    """,
                    cancellationToken: ct
                )
            );

            var done = (
                await conn.QueryAsync<int>(new CommandDefinition("SELECT version FROM schema_migrations", cancellationToken: ct))
            ).ToHashSet();
            var applied = new List<string>();

            foreach (var m in migrations.Where(m => !done.Contains(m.Version)))
            {
                log.LogInformation("Applying migration {Migration}", m.Stem);
                // DDL is non-transactional in MySQL: run the file, then record the version only if it all succeeded.
                await conn.ExecuteAsync(new CommandDefinition(m.Sql, cancellationToken: ct));
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO schema_migrations (version, name, applied_utc) VALUES (@Version, @Name, @now)",
                        new
                        {
                            m.Version,
                            m.Name,
                            now = DateTime.UtcNow,
                        },
                        cancellationToken: ct
                    )
                );
                applied.Add(m.Stem);
            }

            return applied;
        }
        finally
        {
            await conn.ExecuteAsync(new CommandDefinition($"SELECT RELEASE_LOCK({LockExpr})"));
        }
    }

    private static List<Migration> LoadEmbedded()
    {
        var asm = typeof(MigrationRunner).Assembly;
        var list = new List<Migration>();
        foreach (var resource in asm.GetManifestResourceNames())
        {
            var match = FileNamePattern().Match(resource);
            if (!match.Success)
            {
                continue;
            }

            using var stream = asm.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            var versionText = match.Groups["version"].Value;
            var name = match.Groups["name"].Value;
            list.Add(new Migration(int.Parse(versionText), $"{versionText}_{name}", name, reader.ReadToEnd()));
        }

        return list.OrderBy(m => m.Version).ToList();
    }
}
