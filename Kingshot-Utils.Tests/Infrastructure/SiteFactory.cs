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
/// Boots the web app against a throwaway database (kingshot_test_&lt;time&gt;_&lt;guid&gt;) on ConnectionStrings:TestServer. The
/// database arrives already migrated and holding only the seeded rows (a reset one from the pool or a copy of the migrated
/// template, see <see cref="TestDatabases"/>), so startup finds nothing to apply; on dispose it goes back to the pool.
/// </summary>
public sealed class SiteFactory : WebApplicationFactory<Program>
{
    private readonly string _serverConnectionString;
    private readonly string _databaseName;
    private readonly string _defaultConnectionString;
    private Action<IServiceCollection>? _configureTestServices;
    private int _databaseReturned;

    /// <summary>
    /// Test sites do not watch their settings files for changes. Each watcher is a thread of its own on Linux and outlives the
    /// site's disposal, keeping the site's services alive with it: one leaked thread and several megabytes per test.
    /// </summary>
    static SiteFactory() => Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");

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

        server = TestDatabases.WithConnectTimeout(server); // every test connection waits out a stalled handshake
        _serverConnectionString = server;
        _databaseName = TestDatabases.Rent(server);
        _defaultConnectionString = new MySqlConnectionStringBuilder(server) { Database = _databaseName }.ConnectionString;
        SiteLeakReport.Created(this);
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

    private bool _realDeadlines;

    /// <summary>
    /// Keeps the product's request deadlines (10/30/120 s) instead of the generous ones a test site gets. Only the deadline
    /// tests and the settings-defaults tests need this.
    /// </summary>
    public SiteFactory WithRealDeadlines()
    {
        _realDeadlines = true;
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
            services
                .AddHttpClient(Kingshot_Utils.Images.ImageStore.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.MightPulse.Site.MightPulseSiteSource.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            // The MightPulse website is on by default; tests get the API path only unless a test swaps in a source.
            services.AddSingleton<Kingshot_Utils.MightPulse.Site.IMightPulseSiteSource>(new SkippingSiteSource());
            if (!_realDeadlines)
                DeadlineGenerousSettings.Install(services);
            _configureTestServices?.Invoke(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        // Safety guard: tests drop tables, so never run against anything but the throwaway database.
        var actual = host.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<string>("SELECT DATABASE()").GetAwaiter().GetResult();
        if (
            actual is null
            || !actual.StartsWith(TestDatabases.TestPrefix, StringComparison.Ordinal)
            || actual.StartsWith(TestDatabases.TemplatePrefix, StringComparison.Ordinal)
        )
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
        SiteLeakReport.Disposed(this);
        // Dispose can run more than once (Dispose and DisposeAsync); the database goes back to the pool only once, or two
        // tests would share it.
        if (!disposing || Interlocked.Exchange(ref _databaseReturned, 1) == 1)
        {
            return;
        }

        MySqlConnection.ClearAllPools();
        TestDatabases.Return(_serverConnectionString, _databaseName);
    }
}
