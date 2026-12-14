using System.Data;
using System.Text.RegularExpressions;
using Dapper;

namespace Kingshot_Utils.Data;

public sealed partial class MigrationRunner(IMySqlDb db, ILogger<MigrationRunner> log)
{
    // The lock guards one database, so it is named after it: other databases on the same server (test databases running
    // in parallel, a second site) never wait on it. MySQL lock names are at most 64 characters.
    private const string LockExpr = "LEFT(CONCAT('migrations:', DATABASE()), 64)";
    private const int LockTimeoutSeconds = 30;
    private const int LargeMigrationTimeoutSeconds = 600;

    [GeneratedRegex(@"\.Data\.Migrations\.(?<version>\d{4})_(?<name>[^.]+)\.sql$")]
    private static partial Regex FileNamePattern();

    private sealed record Migration(int Version, string Stem, string Name, string Sql);

    /// <summary>Applies pending embedded migrations in version order and returns the stems applied (e.g. "0001_initial").</summary>
    public async Task<IReadOnlyList<string>> ApplyPendingAsync(CancellationToken ct)
    {
        // Migrations can run long ALTERs and backfills: they take the background pool and its command timeout.
        using var lane = DbLane.UseBackground();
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
                if (m.Version == 58)
                    await ApplyRemovalSourcesAsync(conn, ct);
                else if (m.Version == 88)
                    await ApplyRemovalReceiptsAsync(conn, ct);
                // Matched by name, not number: numbers are given at merge (P7) and this one moved from 0108 to 0110.
                else if (m.Stem.EndsWith("_removal_hidden_name", StringComparison.Ordinal))
                    await ApplyRemovalHiddenNameAsync(conn, ct);
                else if (m.Version != 34 || !await CrawlPriorityColumnsExistAsync(conn, ct))
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            m.Sql,
                            commandTimeout: m.Version == 34 ? LargeMigrationTimeoutSeconds : null,
                            cancellationToken: ct
                        )
                    );
                // 0034 can resume after its ALTER succeeded but the large backfill timed out. Keep it separate
                // from the DDL and give it enough time for a production queue with over a million rows.
                if (m.Version == 34)
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "UPDATE crawl_queue SET queue_class = CASE WHEN last_outcome = 'queued' THEN 2 ELSE 1 END, "
                                + "last_fetched_utc = CASE WHEN last_outcome = 'ok' THEN last_attempt_utc ELSE NULL END "
                                + "WHERE last_attempt_utc IS NOT NULL AND queue_class = 0",
                            commandTimeout: LargeMigrationTimeoutSeconds,
                            cancellationToken: ct
                        )
                    );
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
            // A timed-out command can break the connection; MySQL releases its named lock automatically then.
            if (conn.State == ConnectionState.Open)
                await conn.ExecuteAsync(new CommandDefinition($"SELECT RELEASE_LOCK({LockExpr})"));
        }
    }

    // 0058 alters the two privacy tables a factory reset keeps. MySQL DDL is not transactional, so a failure after the first
    // ALTER would leave a half-applied file that fails with "Duplicate column" on every start. Each step runs only if missing.
    private static async Task ApplyRemovalSourcesAsync(IDbConnection conn, CancellationToken ct)
    {
        async Task<bool> HasAsync(string sql, object args) =>
            await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, args, cancellationToken: ct)) > 0;
        Task<bool> ColumnAsync(string table, string column) =>
            HasAsync(
                "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = @table AND column_name = @column",
                new { table, column }
            );
        async Task RunAsync(string sql) => await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct));

        if (!await ColumnAsync("player_removals", "source"))
            await RunAsync("ALTER TABLE player_removals ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'owner'");
        if (!await ColumnAsync("player_removal_requests", "receipt_hash"))
            await RunAsync("ALTER TABLE player_removal_requests ADD COLUMN receipt_hash CHAR(64) NULL");
        if (!await ColumnAsync("player_removal_requests", "source"))
            await RunAsync("ALTER TABLE player_removal_requests ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'form'");
        if (!await ColumnAsync("player_removal_requests", "user_id"))
            await RunAsync("ALTER TABLE player_removal_requests ADD COLUMN user_id BIGINT NULL");
        if (
            !await HasAsync(
                "SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 'player_removal_requests' AND index_name = 'ux_removal_receipt'",
                new { }
            )
        )
            await RunAsync("ALTER TABLE player_removal_requests ADD UNIQUE KEY ux_removal_receipt (receipt_hash)");
    }

    // 0088 alters player_removal_requests too, which a factory reset keeps: the same step-by-step rule as 0058, so a database whose
    // request table already has the columns (a reset, or a half-applied run) resumes instead of failing with "Duplicate column".
    private static async Task ApplyRemovalReceiptsAsync(IDbConnection conn, CancellationToken ct)
    {
        async Task<bool> HasAsync(string sql, object args) =>
            await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, args, cancellationToken: ct)) > 0;
        Task<bool> ColumnAsync(string column) =>
            HasAsync(
                "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'player_removal_requests' AND column_name = @column",
                new { column }
            );
        async Task RunAsync(string sql) => await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct));

        if (!await ColumnAsync("decision_note"))
            await RunAsync("ALTER TABLE player_removal_requests ADD COLUMN decision_note VARCHAR(300) NULL");
        if (!await ColumnAsync("cleared_json"))
            await RunAsync("ALTER TABLE player_removal_requests ADD COLUMN cleared_json JSON NULL");
        if (
            !await HasAsync(
                "SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 'player_removal_requests' AND index_name = 'ix_removal_requests_decided'",
                new { }
            )
        )
            await RunAsync("ALTER TABLE player_removal_requests ADD KEY ix_removal_requests_decided (decided_utc)");
    }

    // 0110 alters player_removals, which a factory reset keeps: the column only if missing, like 0088.
    private static async Task ApplyRemovalHiddenNameAsync(IDbConnection conn, CancellationToken ct)
    {
        var has =
            await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'player_removals' AND column_name = 'hidden_name'",
                    cancellationToken: ct
                )
            ) > 0;
        if (!has)
            await conn.ExecuteAsync(new CommandDefinition("ALTER TABLE player_removals ADD COLUMN hidden_name VARCHAR(100) NULL", cancellationToken: ct));
    }

    private static async Task<bool> CrawlPriorityColumnsExistAsync(IDbConnection conn, CancellationToken ct) =>
        await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() "
                    + "AND table_name = 'crawl_queue' AND column_name IN ('queue_class', 'last_fetched_utc')",
                cancellationToken: ct
            )
        ) == 2;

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
