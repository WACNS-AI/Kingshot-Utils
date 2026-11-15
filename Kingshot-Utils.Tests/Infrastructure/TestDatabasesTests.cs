using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Infrastructure;

public class TestDatabasesTests
{
    private static readonly string Server =
        new ConfigurationBuilder().AddUserSecrets<SiteFactory>(optional: true).AddEnvironmentVariables().Build()[
            "ConnectionStrings:TestServer"
        ]
        ?? throw new InvalidOperationException("ConnectionStrings:TestServer is not configured.");

    private const string AddPlan =
        "INSERT INTO plans (plan_key, name, refresh_min_age_minutes, refreshes_per_hour, plan_rank) VALUES (@k, 'X', 1, 1, 1)";

    [Fact]
    public void Reset_puts_a_used_database_back_to_the_migrated_state()
    {
        var name = TestDatabases.Rent(Server);
        try
        {
            var seededPlans = Scalar(name, "SELECT COUNT(*) FROM plans");
            var seededRoles = Scalar(name, "SELECT COUNT(*) FROM roles");
            Exec(name, "INSERT INTO audit_log (utc, action) VALUES (UTC_TIMESTAMP(6), 'a'), (UTC_TIMESTAMP(6), 'b')");
            Exec(name, AddPlan, "x");
            Exec(name, "DELETE FROM roles WHERE role_key = 'user'");
            MySqlConnection.ClearAllPools();

            Assert.True(TestDatabases.TryReset(Server, name));

            Assert.Equal(0, Scalar(name, "SELECT COUNT(*) FROM audit_log"));
            Assert.Equal(seededPlans, Scalar(name, "SELECT COUNT(*) FROM plans"));
            Assert.Equal(seededRoles, Scalar(name, "SELECT COUNT(*) FROM roles"));
            Assert.Equal(1, Scalar(name, "SELECT COUNT(*) FROM schema_migrations WHERE version = 1"));
            // The AUTO_INCREMENT counters went back too: new rows get the ids they would in a freshly migrated database.
            Exec(name, "INSERT INTO audit_log (utc, action) VALUES (UTC_TIMESTAMP(6), 'c')");
            Assert.Equal(1, Scalar(name, "SELECT MAX(id) FROM audit_log"));
            Exec(name, AddPlan, "y");
            Assert.Equal(seededPlans + 1, Scalar(name, "SELECT MAX(id) FROM plans"));
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(Server, name);
        }
    }

    [Fact]
    public void A_database_whose_schema_changed_is_dropped_not_reused()
    {
        var name = TestDatabases.Rent(Server);
        Exec(name, "ALTER TABLE audit_log ADD COLUMN extra INT NULL");
        MySqlConnection.ClearAllPools();

        TestDatabases.Return(Server, name);

        Assert.Equal(0, Scalar("", $"SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = '{name}'"));
    }

    [Fact]
    public void Cleanup_drops_leftovers_whose_lease_has_ended_and_keeps_databases_in_use()
    {
        var inUse = TestDatabases.Rent(Server);
        // Named like a test database whose process has ended: nobody holds its lease.
        var leftover = $"{TestDatabases.TestPrefix}{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8}_{Guid.NewGuid():N}";
        Exec("", $"CREATE DATABASE `{leftover}`");
        try
        {
            TestDatabases.DropStaleTestDatabases(Server);

            Assert.Equal(0, Scalar("", $"SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = '{leftover}'"));
            Assert.Equal(1, Scalar("", $"SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = '{inUse}'"));
        }
        finally
        {
            TestDatabases.Drop(Server, leftover);
            TestDatabases.Return(Server, inUse);
        }
    }

    private static MySqlConnection Open(string database)
    {
        var conn = new MySqlConnection(new MySqlConnectionStringBuilder(Server) { Database = database }.ConnectionString);
        conn.Open();
        return conn;
    }

    private static void Exec(string database, string sql, string? key = null)
    {
        using var conn = Open(database);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@k", key);
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string database, string sql)
    {
        using var conn = Open(database);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
