using Kingshot_Utils.Data;
using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Data;

public class DbOptionsTests
{
    private const string Server = "Server=127.0.0.1;Port=3306;User ID=u;Password=p;Database=kingshot_test_x";

    private static DbOptions Build(params (string Key, string Value)[] settings)
    {
        var config = new Dictionary<string, string?> { ["ConnectionStrings:Default"] = Server };
        foreach (var (key, value) in settings)
            config[key] = value;
        return DbOptions.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(config).Build());
    }

    [Fact]
    public void Lanes_never_share_a_pool_even_when_configured_identically()
    {
        // The same size and timeout for both lanes must still give two pools: pools are keyed by the exact string.
        var options = Build(
            ("Db:WebPoolSize", "30"),
            ("Db:BackgroundPoolSize", "30"),
            ("Db:WebCommandTimeoutSeconds", "60"),
            ("Db:BackgroundCommandTimeoutSeconds", "60")
        );

        Assert.NotEqual(options.ConnectionString, options.BackgroundConnectionString);
        var web = new MySqlConnectionStringBuilder(options.ConnectionString);
        var background = new MySqlConnectionStringBuilder(options.BackgroundConnectionString!);
        Assert.Equal(DbOptions.WebApplicationName, web.ApplicationName);
        Assert.Equal(DbOptions.BackgroundApplicationName, background.ApplicationName);
    }

    [Fact]
    public void Background_pool_below_the_leadership_minimum_is_rejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Build(("Db:BackgroundPoolSize", "1")));

        Assert.Contains("Db:BackgroundPoolSize", error.Message, StringComparison.Ordinal);
        Assert.Contains(
            DbOptions.MinBackgroundPoolSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Background_pool_at_the_minimum_is_accepted()
    {
        var options = Build(
            ("Db:BackgroundPoolSize", DbOptions.MinBackgroundPoolSize.ToString(System.Globalization.CultureInfo.InvariantCulture))
        );

        Assert.Equal(DbOptions.MinBackgroundPoolSize, options.BackgroundPoolSize);
    }

    [Fact]
    public void Web_pool_size_must_be_at_least_one()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Build(("Db:WebPoolSize", "0")));

        Assert.Contains("Db:WebPoolSize", error.Message, StringComparison.Ordinal);
    }
}
