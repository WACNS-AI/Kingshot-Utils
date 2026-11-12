using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Boots the web app against a throwaway database (kingshot_test_&lt;guid&gt;) created from ConnectionStrings:TestServer.
/// </summary>
public sealed class SiteFactory : WebApplicationFactory<Program>
{
    private readonly string _serverConnectionString;
    private readonly string _databaseName = $"kingshot_test_{Guid.NewGuid():N}";
    private readonly string _defaultConnectionString;
    private Action<IServiceCollection>? _configureTestServices;

    public SiteFactory()
    {
        var config = new ConfigurationBuilder()
            .AddUserSecrets<SiteFactory>(optional: true)
            .AddEnvironmentVariables()
            .Build();

        var server = config["ConnectionStrings:TestServer"];
        if (string.IsNullOrWhiteSpace(server))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:TestServer is not configured, so DB-backed tests cannot run. Set it to a server-level " +
                "connection string (no Database=) whose user can CREATE/DROP DATABASE, e.g. " +
                "dotnet user-secrets set \"ConnectionStrings:TestServer\" \"Server=localhost;Port=3306;User ID=...;Password=...\" " +
                "--project Kingshot-Utils.Tests, or set the environment variable ConnectionStrings__TestServer.");
        }

        _serverConnectionString = server;
        _defaultConnectionString = new MySqlConnectionStringBuilder(server) { Database = _databaseName }.ConnectionString;

        using var conn = new MySqlConnection(_serverConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"CREATE DATABASE `{_databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci";
        cmd.ExecuteNonQuery();
    }

    public SiteFactory ConfigureTestServices(Action<IServiceCollection> configure)
    {
        _configureTestServices += configure;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = _defaultConnectionString,
            ["ConnectionStrings:ReadOnly"] = null,
            ["MightPulse:ApiKey"] = "test-key",
            ["Admin:InitialPassword"] = "owner-pass",
        }));
        builder.ConfigureTestServices(services => _configureTestServices?.Invoke(services));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        MySqlConnection.ClearAllPools();
        using var conn = new MySqlConnection(_serverConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DROP DATABASE IF EXISTS `{_databaseName}`";
        cmd.ExecuteNonQuery();
    }
}
