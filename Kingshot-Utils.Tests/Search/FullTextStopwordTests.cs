using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Search;

/// <summary>
/// The ngram full-text indexes (migration 0015) need innodb_ft_enable_stopword = OFF when they are created. TRUNCATE recreates the
/// index with the session's setting, so a reset on a default session left "Big Ali" unfindable.
/// </summary>
public class FullTextStopwordTests
{
    private static readonly string Server =
        new ConfigurationBuilder().AddUserSecrets<SiteFactory>(optional: true).AddEnvironmentVariables().Build()[
            "ConnectionStrings:TestServer"
        ]
        ?? throw new InvalidOperationException("ConnectionStrings:TestServer is not configured.");

    private const string BigAli =
        """{"governor_id":11111111,"uid":11111112,"player":{"governor_id":11111111,"nick_name":"Big Ali","kid":10,"power":900}}""";

    [Fact]
    public async Task Truncating_search_players_on_a_default_session_keeps_names_findable()
    {
        using var f = new SiteFactory();
        var reset = f.Services.GetRequiredService<DataReset>();

        Assert.True(await reset.TryStartAsync([DataGroup.GameData], "owner"));
        await reset.Completion.WaitAsync(TimeSpan.FromSeconds(30));

        await f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy("player:governor:11111111", BigAli, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null)
            );

        var hits = await f.Services.GetRequiredService<SearchIndex>().SearchPlayersAsync("ali", 25);
        Assert.Contains(hits, h => h.GovernorId == 11111111);
    }

    [Fact]
    public void An_emptied_fulltext_table_is_rebuilt_on_reset()
    {
        var name = TestDatabases.Rent(Server);
        try
        {
            // A default session (stopwords ON) truncates the table: empty, and the index now drops pieces like "al" and "li".
            Exec(name, "TRUNCATE TABLE search_players");
            MySqlConnection.ClearAllPools();

            Assert.True(TestDatabases.TryReset(Server, name));

            Exec(name, "INSERT INTO search_players (governor_id, nick_name, updated_utc) VALUES (11111111, 'Big Ali', UTC_TIMESTAMP(6))");
            Assert.Equal(
                1,
                Scalar(name, "SELECT COUNT(*) FROM search_players WHERE MATCH(nick_name) AGAINST('\"ali\"' IN BOOLEAN MODE)")
            );
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(Server, name);
        }
    }

    [Fact]
    public void A_freshly_migrated_database_finds_Big_Ali_for_ali()
    {
        var name = TestDatabases.Rent(Server);
        try
        {
            Exec(name, "INSERT INTO search_players (governor_id, nick_name, updated_utc) VALUES (11111111, 'Big Ali', UTC_TIMESTAMP(6))");
            Exec(name, "INSERT INTO search_alliances (kid, tag, name, updated_utc) VALUES (10, 'ALI', 'Big Ali Clan', UTC_TIMESTAMP(6))");
            Assert.Equal(
                1,
                Scalar(name, "SELECT COUNT(*) FROM search_players WHERE MATCH(nick_name) AGAINST('\"ali\"' IN BOOLEAN MODE)")
            );
            Assert.Equal(
                1,
                Scalar(name, "SELECT COUNT(*) FROM search_alliances WHERE MATCH(name) AGAINST('\"ali\"' IN BOOLEAN MODE)")
            );
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            TestDatabases.Drop(Server, name);
        }
    }

    private static MySqlConnection Open(string database)
    {
        var conn = new MySqlConnection(new MySqlConnectionStringBuilder(Server) { Database = database }.ConnectionString);
        conn.Open();
        return conn;
    }

    private static void Exec(string database, string sql)
    {
        using var conn = Open(database);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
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
