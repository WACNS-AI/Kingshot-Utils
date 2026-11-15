using Kingshot_Utils.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
        var config = new ConfigurationBuilder().AddUserSecrets<SiteFactory>(optional: true).AddEnvironmentVariables().Build();

        var server = config["ConnectionStrings:TestServer"];
        if (string.IsNullOrWhiteSpace(server))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:TestServer is not configured, so DB-backed tests cannot run. Set it to a server-level "
                    + "connection string (no Database=) whose user can CREATE/DROP DATABASE, e.g. "
                    + "dotnet user-secrets set \"ConnectionStrings:TestServer\" \"Server=localhost;Port=3306;User ID=...;Password=...\" "
                    + "--project Kingshot-Utils.Tests, or set the environment variable ConnectionStrings__TestServer."
            );
        }

        _serverConnectionString = server;
        _defaultConnectionString = new MySqlConnectionStringBuilder(server) { Database = _databaseName }.ConnectionString;

        using var conn = new MySqlConnection(_serverConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"CREATE DATABASE `{_databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci";
        cmd.ExecuteNonQuery();
    }

    /// <summary>Connection string of this factory's throwaway database (lets a second factory share it).</summary>
    public string DefaultConnectionString => _defaultConnectionString;

    /// <summary>Fixed 32-byte test master key (base64).</summary>
    public const string TestMasterKey = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    private readonly Dictionary<string, string?> _extraConfig = new();

    public SiteFactory WithConfig(string key, string? value)
    {
        _extraConfig[key] = value;
        return this;
    }

    public SiteFactory ConfigureTestServices(Action<IServiceCollection> configure)
    {
        _configureTestServices += configure;
        return this;
    }

    private string? _environment;

    /// <summary>Runs the app as <paramref name="environment"/> (the factory's default is Development).</summary>
    public SiteFactory WithEnvironment(string environment)
    {
        _environment = environment;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var config = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = _defaultConnectionString,
            ["ConnectionStrings:ReadOnly"] = null,
            ["MightPulse:ApiKey"] = "test-key",
            ["Admin:InitialPassword"] = "owner-pass",
            ["Secrets:MasterKey"] = TestMasterKey,
        };
        foreach (var (key, value) in _extraConfig)
            config[key] = value; // WithConfig overrides the defaults
        if (_environment is not null)
            builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(config));
        builder.ConfigureTestServices(services =>
        {
            // Tests never reach the internet: outside sites answer through an offline handler unless a test swaps it.
            services
                .AddHttpClient(Kingshot_Utils.GiftCodes.Sources.GiftCodeFetcher.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.GiftCodes.Redeem.CenturyGamesRedeemer.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.Security.RecaptchaValidator.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            _configureTestServices?.Invoke(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        // Safety guard: tests drop tables, so never run against anything but the throwaway database.
        var actual = host.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<string>("SELECT DATABASE()").GetAwaiter().GetResult();
        if (actual is null || !actual.StartsWith("kingshot_test_", StringComparison.Ordinal))
        {
            host.Dispose();
            throw new InvalidOperationException(
                $"SiteFactory refused to run: the app is connected to database '{actual ?? "(none)"}', not a 'kingshot_test_*' database. "
                    + "Tests must never touch a real database."
            );
        }

        return host;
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
