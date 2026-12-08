using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Hands out throwaway test databases cheaply. Creating and dropping InnoDB tables is what makes a fresh database slow (on
/// Windows about 2.6 s to create the tables, whether by migrating or by copying, and 0.9 s to drop them), so databases are
/// reused instead:
/// <list type="bullet">
/// <item>The embedded migrations run once into a template database (kingshot_test_tmpl_&lt;hash of the migration files&gt;),
/// rebuilt whenever a migration is added or edited and shared by test processes on the same server.</item>
/// <item>A new test database is a copy of the template's tables and seeded rows.</item>
/// <item>When a test is done, its database is reset to the template's state (every row deleted, the seeded rows put back,
/// AUTO_INCREMENT counters restored) and handed to the next test. A database whose schema a test changed (a table dropped,
/// added or altered; a view, trigger, routine or event added) is dropped instead, so every test still starts from exactly
/// what the migrations produce.</item>
/// </list>
/// MigrationRunnerTests still runs the real migrations from scratch, on a database of its own.
/// </summary>
internal static partial class TestDatabases
{
    /// <summary>Every test database starts with this; the app refuses to run against anything else.</summary>
    public const string TestPrefix = "kingshot_test_";

    // Inside the test prefix because the test server's user may only be granted kingshot_test_% databases.
    public const string TemplatePrefix = "kingshot_test_tmpl_";

    /// <summary>An older-style test database (no lease) whose tables are this old is a leftover.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);

    [GeneratedRegex(@"\.Data\.Migrations\.\d{4}_[^.]+\.sql$")]
    private static partial Regex MigrationResource();

    [GeneratedRegex(@"^kingshot_test_(?<ts>[0-9a-f]{8})_[0-9a-f]{32}$")]
    private static partial Regex StampedName();

    [GeneratedRegex(@" AUTO_INCREMENT=(?<n>\d+)")]
    private static partial Regex AutoIncrement();

    /// <param name="Name">Table name.</param>
    /// <param name="CreateSql">The template's SHOW CREATE TABLE (with its AUTO_INCREMENT counter).</param>
    /// <param name="Shape">CreateSql without the counter: what a reused copy must still match.</param>
    /// <param name="Counter">The template's AUTO_INCREMENT counter, or null when it shows none.</param>
    /// <param name="InsertColumns">Column list for copying the seeded rows, or null when the template table is empty.</param>
    private sealed record TableCopy(string Name, string CreateSql, string Shape, long? Counter, string? InsertColumns);

    private sealed record Template(string Name, IReadOnlyList<TableCopy> Tables, long OtherObjects);

    private static readonly object Gate = new();
    private static Template? _template;
    private static string? _templateServer;
    private static readonly ConcurrentQueue<(string Server, string Name)> Pool = new();
    private static bool _cleanupRegistered;

    // One connection per server holds a named lock (the database's own name) on every test database this process made.
    // The lock goes when the process ends, however it ends, so a database whose lock is free is a leftover any run may drop.
    private static readonly object LeaseGate = new();
    private static readonly Dictionary<string, MySqlConnection> LeaseConnections = new();

    /// <summary>
    /// Returns a test database on <paramref name="serverConnectionString"/> holding the fully migrated schema and its seeded
    /// rows and nothing else: a reset one from the pool, or a new copy of the template.
    /// </summary>
    public static string Rent(string serverConnectionString)
    {
        var template = GetTemplate(serverConnectionString);
        var skipped = new List<(string, string)>();
        string? name = null;
        while (Pool.TryDequeue(out var pooled))
        {
            if (pooled.Server == serverConnectionString)
            {
                name = pooled.Name;
                break;
            }

            skipped.Add(pooled);
        }

        foreach (var other in skipped)
        {
            Pool.Enqueue(other);
        }

        return name ?? CreateCopy(serverConnectionString, template);
    }

    /// <summary>
    /// A new copy of the template that never enters the pool: for a test that drops or rebuilds the whole schema. The caller
    /// must <see cref="Drop"/> it when done.
    /// </summary>
    public static string CreateDedicated(string serverConnectionString) =>
        CreateCopy(serverConnectionString, GetTemplate(serverConnectionString));

    /// <summary>Resets a database a test is done with and pools it, or drops it when the test changed its schema.</summary>
    public static void Return(string serverConnectionString, string name)
    {
        if (Pool.Any(p => p.Name == name))
        {
            return; // already back (returned twice): pooling it again would hand it to two tests at once
        }

        try
        {
            if (TryReset(serverConnectionString, name))
            {
                Pool.Enqueue((serverConnectionString, name));
                return;
            }
        }
        catch (MySqlException)
        {
            // Could not reset (a lock still held by something running, say): drop it; a later test gets a fresh copy.
        }

        Drop(serverConnectionString, name);
    }

    public static void Drop(string serverConnectionString, string name)
    {
        using (var conn = Open(serverConnectionString))
        {
            Execute(conn, $"DROP DATABASE IF EXISTS `{name}`");
        }

        Lease(serverConnectionString, "SELECT RELEASE_LOCK(@n)", name);
    }

    /// <summary>Runs a GET_LOCK or RELEASE_LOCK for <paramref name="name"/> on this process's lease connection.</summary>
    private static long? Lease(string serverConnectionString, string sql, string name)
    {
        lock (LeaseGate)
        {
            if (!LeaseConnections.TryGetValue(serverConnectionString, out var conn))
            {
                // Unpooled, so SiteFactory's MySqlConnection.ClearAllPools never closes it (that would free every lease).
                conn = Open(new MySqlConnectionStringBuilder(serverConnectionString) { Pooling = false }.ConnectionString);
                LeaseConnections[serverConnectionString] = conn;
            }

            return Scalar<long?>(conn, sql, ("@n", name));
        }
    }

    private static string CreateCopy(string serverConnectionString, Template template)
    {
        // The creation time (unix seconds, hex) is in the name for anyone looking at the server; the lease says whether it is
        // still in use.
        var name = $"{TestPrefix}{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8}_{Guid.NewGuid():N}";
        if (Lease(serverConnectionString, "SELECT GET_LOCK(@n, 0)", name) != 1)
        {
            throw new InvalidOperationException($"Could not take the lease on the new test database {name}.");
        }

        var sql = new StringBuilder();
        sql.Append($"CREATE DATABASE `{name}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;");
        sql.Append($"USE `{name}`;");
        sql.Append(SessionForCreates);
        foreach (var t in template.Tables)
        {
            sql.Append(t.CreateSql).Append(';');
        }

        AppendSeedRows(sql, name, template);
        sql.Append("SET FOREIGN_KEY_CHECKS = 1;");

        using var conn = Open(serverConnectionString);
        Execute(conn, sql.ToString());
        return name;
    }

    /// <summary>
    /// Session settings for creating the copied tables. FOREIGN_KEY_CHECKS off lets tables come in any order. Stopwords off
    /// matches 0015_search_index: InnoDB fixes the stopword setting into a full-text index when it is created, and SHOW
    /// CREATE TABLE does not show it, so a copy made with the default (stopwords on) would not find names like "a" or "the".
    /// </summary>
    private const string SessionForCreates = "SET FOREIGN_KEY_CHECKS = 0; SET SESSION innodb_ft_enable_stopword = OFF;";

    private static void AppendSeedRows(StringBuilder sql, string name, Template template)
    {
        foreach (var t in template.Tables.Where(t => t.InsertColumns is not null))
        {
            sql.Append($"INSERT INTO `{name}`.`{t.Name}` ({t.InsertColumns}) SELECT {t.InsertColumns} FROM `{template.Name}`.`{t.Name}`;");
        }
    }

    /// <summary>
    /// Puts <paramref name="name"/> back to the template's state. Returns false, changing nothing, when its schema no longer
    /// matches the template's.
    /// </summary>
    internal static bool TryReset(string serverConnectionString, string name)
    {
        var template = GetTemplate(serverConnectionString);
        var zz = System.Diagnostics.Stopwatch.StartNew();
        using var conn = Open(serverConnectionString);
        var zzOpen = zz.Elapsed.TotalMilliseconds;

        var tables = TableNames(conn, name, baseTablesOnly: false).ToHashSet(StringComparer.Ordinal);
        if (tables.Count != template.Tables.Count || CountOtherObjects(conn, name) != template.OtherObjects)
        {
            return false;
        }

        var zzInfo = zz.Elapsed.TotalMilliseconds;
        var sql = new StringBuilder();
        sql.Append($"USE `{name}`;");
        sql.Append(SessionForCreates);
        var counters = new StringBuilder();
        foreach (var t in template.Tables)
        {
            if (!tables.Contains(t.Name))
            {
                return false;
            }

            var current = ShowCreateTable(conn, name, t.Name);
            if (AutoIncrement().Replace(current, "") != t.Shape)
            {
                return false;
            }

            if (
                t.Shape.Contains("FULLTEXT", StringComparison.Ordinal)
                && Scalar<long>(conn, $"SELECT EXISTS (SELECT 1 FROM `{name}`.`{t.Name}`)") == 1
            )
            {
                // A full-text index keeps deleted rows until it is optimized, so a used one is rebuilt rather than emptied.
                sql.Append($"DROP TABLE `{t.Name}`;").Append(t.CreateSql).Append(';');
                continue;
            }

            sql.Append($"DELETE FROM `{t.Name}`;");
            if (CounterOf(current) != t.Counter)
            {
                // After the reset only the seeded rows are left, so the counter can go back to the template's.
                counters.Append($"ALTER TABLE `{t.Name}` AUTO_INCREMENT = {t.Counter ?? 1};");
            }
        }

        var zzShow = zz.Elapsed.TotalMilliseconds;
        var zzDrops = System.Text.RegularExpressions.Regex.Matches(sql.ToString(), "DROP TABLE").Count;
        Execute(conn, sql.ToString());
        var zzDel = zz.Elapsed.TotalMilliseconds;
        var zzSeed = new StringBuilder();
        AppendSeedRows(zzSeed, name, template);
        Execute(conn, zzSeed.ToString());
        var zzSeeded = zz.Elapsed.TotalMilliseconds;
        counters.Append("SET FOREIGN_KEY_CHECKS = 1;");
        Execute(conn, counters.ToString());
        var zzEnd = zz.Elapsed.TotalMilliseconds;
        ZzReset.Enqueue([zzOpen, zzInfo - zzOpen, zzShow - zzInfo, zzDel - zzShow, zzSeeded - zzDel, zzEnd - zzSeeded, zzDrops, System.Text.RegularExpressions.Regex.Matches(counters.ToString(), "ALTER TABLE").Count]);
        return true;
    }

    public static readonly ConcurrentQueue<double[]> ZzReset = new();

    private static long? CounterOf(string createSql) =>
        AutoIncrement().Match(createSql) is { Success: true } m ? long.Parse(m.Groups["n"].Value) : null;

    private static Template GetTemplate(string serverConnectionString)
    {
        lock (Gate)
        {
            if (_template is not null && _templateServer == serverConnectionString)
            {
                return _template;
            }

            CheckFullTextMigrations();
            DropStaleTestDatabases(serverConnectionString);
            _template = BuildOrReuseTemplate(serverConnectionString);
            _templateServer = serverConnectionString;
            if (!_cleanupRegistered)
            {
                // Pooled databases go when the test process ends, as far as it gets before the process is gone; the next run's
                // DropStaleTestDatabases takes the rest, since their leases end with this process.
                AppDomain.CurrentDomain.ProcessExit += (_, _) => DropPooled();
                _cleanupRegistered = true;
            }

            return _template;
        }
    }

    private static void DropPooled()
    {
        while (Pool.TryDequeue(out var pooled))
        {
            try
            {
                Drop(pooled.Server, pooled.Name);
            }
            catch (MySqlException)
            {
                // Best effort at exit; the next run drops it.
            }
        }
    }

    /// <summary>Hash of every embedded migration's name and text: any added or edited migration names a new template.</summary>
    private static string MigrationsHash()
    {
        var asm = typeof(MigrationRunner).Assembly;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var resource in asm.GetManifestResourceNames().Where(r => MigrationResource().IsMatch(r)).Order(StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(resource + "\n"));
            using var stream = asm.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            sha.AppendData(Encoding.UTF8.GetBytes(reader.ReadToEnd() + "\n"));
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset())[..16];
    }

    /// <summary>Copies create full-text indexes with stopwords off (see SessionForCreates); a migration that wants them on breaks that.</summary>
    private static void CheckFullTextMigrations()
    {
        var asm = typeof(MigrationRunner).Assembly;
        foreach (var resource in asm.GetManifestResourceNames().Where(r => MigrationResource().IsMatch(r)))
        {
            using var stream = asm.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();
            if (
                sql.Contains("FULLTEXT", StringComparison.OrdinalIgnoreCase)
                && !sql.Contains("innodb_ft_enable_stopword = OFF", StringComparison.OrdinalIgnoreCase)
            )
            {
                throw new InvalidOperationException(
                    $"{resource} creates a full-text index without SET SESSION innodb_ft_enable_stopword = OFF. Test databases are "
                        + "copied with stopwords off; update TestDatabases.SessionForCreates to copy this index the way the migration makes it."
                );
            }
        }
    }

    private static int MigrationCount() =>
        typeof(MigrationRunner).Assembly.GetManifestResourceNames().Count(r => MigrationResource().IsMatch(r));

    private static Template BuildOrReuseTemplate(string serverConnectionString)
    {
        var name = TemplatePrefix + MigrationsHash();
        using var conn = Open(serverConnectionString);

        // Server-wide lock: test processes from other worktrees share this server, and only one may build a template.
        if (Scalar<long?>(conn, "SELECT GET_LOCK(@n, 300)", ("@n", name)) != 1)
        {
            throw new InvalidOperationException($"Could not acquire the lock to build the test template database {name}.");
        }

        try
        {
            if (!IsComplete(conn, name))
            {
                Execute(conn, $"DROP DATABASE IF EXISTS `{name}`");
                Execute(conn, $"CREATE DATABASE `{name}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
                var templateConnectionString = new MySqlConnectionStringBuilder(serverConnectionString)
                {
                    Database = name,
                }.ConnectionString;
                var options = DbOptions.FromConfiguration(
                    new ConfigurationBuilder()
                        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = templateConnectionString })
                        .Build()
                );
                new MigrationRunner(new MySqlDb(options), NullLogger<MigrationRunner>.Instance)
                    .ApplyPendingAsync(CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
                MySqlConnection.ClearPool(new MySqlConnection(options.ConnectionString));
            }

            return ReadTemplate(conn, name);
        }
        finally
        {
            Execute(conn, "SELECT RELEASE_LOCK(@n)", ("@n", name));
        }
    }

    /// <summary>A template is complete when it recorded every embedded migration (a version is recorded only after it ran).</summary>
    private static bool IsComplete(MySqlConnection conn, string name)
    {
        var tableExists =
            Scalar<long>(
                conn,
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @s AND table_name = 'schema_migrations'",
                ("@s", name)
            ) == 1;
        return tableExists && Scalar<long>(conn, $"SELECT COUNT(*) FROM `{name}`.schema_migrations") == MigrationCount();
    }

    private static Template ReadTemplate(MySqlConnection conn, string name)
    {
        var tables = new List<TableCopy>();
        foreach (var table in TableNames(conn, name, baseTablesOnly: true))
        {
            var createSql = ShowCreateTable(conn, name, table);

            string? insertColumns = null;
            if (Scalar<long>(conn, $"SELECT EXISTS (SELECT 1 FROM `{name}`.`{table}`)") == 1)
            {
                // Generated columns cannot be inserted into; they recompute from the copied values.
                var columns = new List<string>();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    "SELECT column_name FROM information_schema.columns WHERE table_schema = @s AND table_name = @t "
                    + "AND extra NOT LIKE '%GENERATED%' ORDER BY ordinal_position";
                cmd.Parameters.AddWithValue("@s", name);
                cmd.Parameters.AddWithValue("@t", table);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    columns.Add($"`{reader.GetString(0)}`");
                }

                insertColumns = string.Join(", ", columns);
            }

            tables.Add(new TableCopy(table, createSql, AutoIncrement().Replace(createSql, ""), CounterOf(createSql), insertColumns));
        }

        var other = CountOtherObjects(conn, name);
        if (other != 0)
        {
            // Copies are made from SHOW CREATE TABLE only; a migration that adds a view or trigger needs this class extended.
            throw new InvalidOperationException(
                $"The test template {name} holds views, triggers, routines or events, which TestDatabases does not copy yet."
            );
        }

        return new Template(name, tables, other);
    }

    private static List<string> TableNames(MySqlConnection conn, string schema, bool baseTablesOnly)
    {
        var names = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT table_name FROM information_schema.tables WHERE table_schema = @s"
            + (baseTablesOnly ? " AND table_type = 'BASE TABLE'" : "")
            + " ORDER BY table_name";
        cmd.Parameters.AddWithValue("@s", schema);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static string ShowCreateTable(MySqlConnection conn, string schema, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SHOW CREATE TABLE `{schema}`.`{table}`";
        using var reader = cmd.ExecuteReader();
        reader.Read();
        return reader.GetString(1);
    }

    /// <summary>Views, triggers, routines and events in <paramref name="schema"/>: a test that added one changed the schema.</summary>
    private static long CountOtherObjects(MySqlConnection conn, string schema) =>
        Scalar<long>(
            conn,
            """
            SELECT (SELECT COUNT(*) FROM information_schema.views WHERE table_schema = @s)
                 + (SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema = @s)
                 + (SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema = @s)
                 + (SELECT COUNT(*) FROM information_schema.events WHERE event_schema = @s)
            """,
            ("@s", schema)
        );

    /// <summary>
    /// Drops test databases left behind by runs that ended (finished, crashed or killed), never one a test process running
    /// right now uses (other worktrees share the server): a database made by this class is a leftover once nobody holds its
    /// lease; an older-style one (made before leases, by code still on other branches) once its tables are hours old.
    /// Templates are kept.
    /// </summary>
    internal static void DropStaleTestDatabases(string serverConnectionString)
    {
        using var conn = Open(serverConnectionString);
        var now = DateTimeOffset.UtcNow;
        var stale = new List<string>();
        var leased = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            // An older-style database with no tables is left: it may belong to a SiteFactory that has not booted yet.
            cmd.CommandText = """
                SELECT s.schema_name, MAX(t.create_time)
                FROM information_schema.schemata s
                LEFT JOIN information_schema.tables t ON t.table_schema = s.schema_name
                WHERE s.schema_name LIKE 'kingshot\_test\_%' AND s.schema_name NOT LIKE 'kingshot\_test\_tmpl\_%'
                GROUP BY s.schema_name
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var schema = reader.GetString(0);
                if (StampedName().IsMatch(schema))
                {
                    leased.Add(schema);
                }
                else if (
                    !reader.IsDBNull(1)
                    && now - new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Local)) > StaleAfter
                )
                {
                    stale.Add(schema);
                }
            }
        }

        stale.AddRange(leased.Where(schema => Scalar<long?>(conn, "SELECT IS_FREE_LOCK(@n)", ("@n", schema)) == 1));
        foreach (var schema in stale)
        {
            Execute(conn, $"DROP DATABASE IF EXISTS `{schema}`");
        }
    }

    /// <summary>
    /// Seconds a test connection waits for the server's handshake: the driver's default. It was 60 for a while, on the theory that a
    /// stalled connect on a shared CI runner would finish if given longer; it never did, and the longer wait only outlasted the tests'
    /// own limits (the stall was in Docker's port forwarding, see the workflow). Tests only: production strings are not touched.
    /// </summary>
    public const int ConnectTimeoutSeconds = 15;

    /// <summary>The connection string with the test connect timeout (a longer one already in it is kept).</summary>
    public static string WithConnectTimeout(string connectionString)
    {
        var builder = new MySqlConnectionStringBuilder(connectionString);
        if (builder.ConnectionTimeout < ConnectTimeoutSeconds)
            builder.ConnectionTimeout = ConnectTimeoutSeconds;
        return builder.ConnectionString;
    }

    private static MySqlConnection Open(string serverConnectionString)
    {
        var conn = new MySqlConnection(WithConnectTimeout(serverConnectionString));
        conn.Open();
        return conn;
    }

    private static void Execute(MySqlConnection conn, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args)
        {
            cmd.Parameters.AddWithValue(n, v);
        }

        cmd.ExecuteNonQuery();
    }

    private static T Scalar<T>(MySqlConnection conn, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args)
        {
            cmd.Parameters.AddWithValue(n, v);
        }

        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? default! : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }
}
