using Microsoft.Extensions.FileProviders;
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

    private bool _plansPageAtDefault;

    /// <summary>
    /// Leaves <c>nav.plans_page_enabled</c> at its default (off) and writes no settings row, so <c>/plans</c> redirects to <c>/account</c>. Every other test site switches the
    /// setting on, so the Plans page itself (which many tests open) is reachable behind the legacy redirects.
    /// </summary>
    public SiteFactory WithPlansPageAtDefault()
    {
        _plansPageAtDefault = true;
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
                .AddHttpClient(Kingshot_Utils.Features.GiftCodes.Sources.GiftCodeFetcher.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.Features.GiftCodes.Redeem.CenturyGamesRedeemer.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.Security.RecaptchaValidator.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.Features.Images.ImageStore.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            services
                .AddHttpClient(Kingshot_Utils.MightPulse.Site.MightPulseSiteSource.ClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineHttpHandler());
            // The MightPulse website is on by default; tests get the API path only unless a test swaps in a source.
            services.AddSingleton<Kingshot_Utils.MightPulse.Site.IMightPulseSiteSource>(new SkippingSiteSource());
            if (!_realDeadlines)
                DeadlineGenerousSettings.Install(services);
            _configureTestServices?.Invoke(services);
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                var i = services.IndexOf(d);
                services[i] = ServiceDescriptor.Singleton<IHostedService>(sp => new ZzTimed(d.ImplementationInstance as IHostedService ?? (d.ImplementationFactory is not null ? (IHostedService)d.ImplementationFactory(sp) : (IHostedService)ActivatorUtilities.CreateInstance(sp, d.ImplementationType!))));
            }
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

        if (!_plansPageAtDefault)
            host.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>()
                .SetAsync(Kingshot_Utils.Features.Shell.LegacyRedirectSettings.PlansPageEnabled.Key, "true", "test")
                .GetAwaiter()
                .GetResult();

        // The site's file providers are not the container's to dispose, so ASP.NET leaves them (and any file watcher they
        // started) behind when the site shuts down. Remembered here, disposed with the factory.
        var env = host.Services.GetRequiredService<IWebHostEnvironment>();
        _fileProvidersToDispose?.Add(env.ContentRootFileProvider);
        _fileProvidersToDispose?.Add(env.WebRootFileProvider);
        // The Development host also reads the user-secrets file with reloadOnChange: its PhysicalFileProvider and the watcher on
        // the secrets folder belong to the config source, and nothing disposes them (the config provider only drops its
        // change-token registration). Where that file exists (this Windows PC, not CI) the watcher's pending ReadDirectoryChangesW
        // keeps the ExecutionContext, and through it the whole disposed site, reachable for good (found with a heap dump).
        if (host.Services.GetService<IConfiguration>() is IConfigurationRoot root)
        {
            foreach (var provider in root.Providers.OfType<FileConfigurationProvider>())
                _fileProvidersToDispose?.Add(provider.Source.FileProvider);
        }
        _host = host;
        return host;
    }

    public static readonly System.Collections.Concurrent.ConcurrentQueue<double[]> ZzTimes = new();
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> ZzHosted = new();

    private sealed class ZzTimed(IHostedService inner) : IHostedService
    {
        public async Task StartAsync(CancellationToken ct)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await inner.StartAsync(ct);
            ZzHosted.AddOrUpdate(inner.GetType().Name, sw.Elapsed.TotalMilliseconds, (_, v) => v + sw.Elapsed.TotalMilliseconds);
        }

        public Task StopAsync(CancellationToken ct) => inner.StopAsync(ct);
    }

    private IHost? _host;
    private List<IFileProvider>? _fileProvidersToDispose = [];

    /// <summary>
    /// Stops the file watchers a disposed site left running. On Linux each one is a thread of its own that also keeps the
    /// site's services reachable; a full run ended with about 1,000 such threads and 7 GB, which starved the CI runner.
    /// </summary>
    private static void DisposeProvider(IFileProvider? provider)
    {
        switch (provider)
        {
            case CompositeFileProvider composite:
                foreach (var inner in composite.FileProviders)
                    DisposeProvider(inner);
                break;
            case IDisposable disposable:
                disposable.Dispose();
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Found before the site shuts down (the pipeline is still whole), disposed after it.
        var zz = System.Diagnostics.Stopwatch.StartNew();
        var limiters = disposing && Interlocked.Exchange(ref _host, null) is { } host ? SiteRateLimiters.Find(host) : [];
        var zz0 = zz.Elapsed.TotalMilliseconds;
        base.Dispose(disposing);
        var zz1 = zz.Elapsed.TotalMilliseconds;
        SiteLeakReport.Disposed(this);
        foreach (var limiter in limiters)
            limiter.Dispose();
        if (disposing)
        {
            foreach (var provider in Interlocked.Exchange(ref _fileProvidersToDispose, null) ?? [])
                DisposeProvider(provider);
        }
        // Dispose can run more than once (Dispose and DisposeAsync); the database goes back to the pool only once, or two
        // tests would share it.
        if (!disposing || Interlocked.Exchange(ref _databaseReturned, 1) == 1)
        {
            return;
        }

        var zz2 = zz.Elapsed.TotalMilliseconds;
        MySqlConnection.ClearAllPools();
        var zz3 = zz.Elapsed.TotalMilliseconds;
        TestDatabases.Return(_serverConnectionString, _databaseName);
        var zz4 = zz.Elapsed.TotalMilliseconds;
        ZzTimes.Enqueue([zz0, zz1 - zz0, zz2 - zz1, zz3 - zz2, zz4 - zz3]);
    }
}
