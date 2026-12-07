using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Data;

public class FactoryResetTests
{
    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public int Stops;
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => Interlocked.Increment(ref Stops);
    }

    [Fact]
    public async Task Factory_reset_then_migrations_give_a_fresh_database_and_keep_removals()
    {
        var server = new ConfigurationBuilder().AddUserSecrets<SiteFactory>(optional: true).AddEnvironmentVariables().Build()[
            "ConnectionStrings:TestServer"
        ];
        Assert.False(string.IsNullOrWhiteSpace(server), "ConnectionStrings:TestServer is not configured");

        // A database of this test's own: the reset drops the whole schema, so it must never be one that is pooled and reused.
        var name = TestDatabases.CreateDedicated(server);
        var connectionString = new MySqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            var options = DbOptions.FromConfiguration(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connectionString })
                    .Build()
            );
            var db = new MySqlDb(options);
            var migrations = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations");
            Assert.True(migrations > 1);
            await db.ExecuteAsync(
                "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
            );
            await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('999', UTC_TIMESTAMP(6))");
            await db.ExecuteAsync("DELETE FROM roles");
            await db.ExecuteAsync("INSERT INTO app_flags (name, set_utc) VALUES ('x', UTC_TIMESTAMP(6))");

            var lifetime = new FakeLifetime();
            await new FactoryReset(db, lifetime, NullLogger<FactoryReset>.Instance).RunAsync("owner");

            Assert.Equal(1, lifetime.Stops);
            var left = (
                await db.QueryAsync<string>("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()")
            ).OrderBy(t => t, StringComparer.Ordinal);
            Assert.Equal(["player_removal_requests", "player_removals", "schema_migrations"], left);
            Assert.Equal(FactoryReset.KeptMigrationVersions.Count, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations"));

            // What the host's restart does.
            var applied = await new MigrationRunner(db, NullLogger<MigrationRunner>.Instance).ApplyPendingAsync(CancellationToken.None);
            Assert.DoesNotContain("0021_player_removals", applied);
            Assert.DoesNotContain("0058_player_removals_self_service", applied);
            Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM users"));
            Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM app_flags"));
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM plans") > 0);
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM roles") > 0);
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM event_types") > 0);
            Assert.Equal("Idle", await db.ExecuteScalarAsync<string>("SELECT state FROM search_rebuild_state WHERE id = 1"));
            Assert.Equal("Idle", await db.ExecuteScalarAsync<string>("SELECT state FROM data_reset_state WHERE id = 1"));
            Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_removals WHERE governor_id = '999'"));
            Assert.Equal(migrations, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations"));
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(server, name);
        }
    }

    private static string Server()
    {
        var server = new ConfigurationBuilder().AddUserSecrets<SiteFactory>(optional: true).AddEnvironmentVariables().Build()[
            "ConnectionStrings:TestServer"
        ];
        Assert.False(string.IsNullOrWhiteSpace(server), "ConnectionStrings:TestServer is not configured");
        return server!;
    }

    private static MySqlDb Open(string server, string name) =>
        new(
            DbOptions.FromConfiguration(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Default"] = new MySqlConnectionStringBuilder(server) { Database = name }.ConnectionString,
                        }
                    )
                    .Build()
            )
        );

    // What Program.cs does at boot.
    private static async Task StartupAsync(MySqlDb db)
    {
        await FactoryReset.FinishPendingAsync(db, NullLogger.Instance);
        await new MigrationRunner(db, NullLogger<MigrationRunner>.Instance).ApplyPendingAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_factory_reset_cut_off_halfway_finishes_at_the_next_start()
    {
        var server = Server();
        var name = TestDatabases.CreateDedicated(server);
        try
        {
            var db = Open(server, name);
            var migrations = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations");
            await db.ExecuteAsync(
                "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
            );
            await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('999', UTC_TIMESTAMP(6))");
            // The crash: marker written, then only some tables dropped.
            await db.ExecuteAsync(
                "INSERT INTO schema_migrations (version, name, applied_utc) VALUES (@v, 'factory_reset_pending', UTC_TIMESTAMP(6))",
                new { v = FactoryReset.PendingMarkerVersion }
            );
            await using (var conn = await db.OpenAsync(false, CancellationToken.None))
            {
                await Dapper.SqlMapper.ExecuteAsync(conn, "SET FOREIGN_KEY_CHECKS = 0");
                await Dapper.SqlMapper.ExecuteAsync(conn, "DROP TABLE plans, roles, event_types");
            }

            await StartupAsync(db);

            Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM users"));
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM plans") > 0);
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM roles") > 0);
            Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM event_types") > 0);
            Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_removals WHERE governor_id = '999'"));
            Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 0"));
            Assert.Equal(migrations, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations"));
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(server, name);
        }
    }

    [Fact]
    public async Task Startup_without_a_marker_changes_nothing()
    {
        var server = Server();
        var name = TestDatabases.CreateDedicated(server);
        try
        {
            var db = Open(server, name);
            await db.ExecuteAsync(
                "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
            );
            var migrations = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations");

            await StartupAsync(db);

            Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM users"));
            Assert.Equal(migrations, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM schema_migrations"));
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(server, name);
        }
    }
}
