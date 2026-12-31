using System.Net;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse;

public static class MightPulseServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MightPulse stack: options, the named HttpClient with the Authorization header redacted
    /// from logs, the singleton key pool (per-account-group governors, per-key breakers) and cache, the per-lease client factory,
    /// and IMightPulseClient as a <see cref="ResilientMightPulseClient"/>. The caller registers
    /// <see cref="IApiKeyStore"/>, which the pool reads its keys from.
    /// </summary>
    public static IServiceCollection AddMightPulse(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MightPulseOptions>(configuration.GetSection(MightPulseOptions.SectionName));
        services
            .AddHttpClient(
                MightPulseClientFactory.HttpClientName,
                (sp, http) =>
                {
                    http.Timeout = sp.GetRequiredService<IOptions<MightPulseOptions>>().Value.Timeout;
                }
            )
            // A full transfer group is 3 MB, 0.7 MB compressed.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
            .RedactLoggedHeaders(h => h.Equals("Authorization", StringComparison.OrdinalIgnoreCase));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ApiKeyPool>();
        services.AddSingleton<DataSourceStatusService>();
        services.AddSingleton<ApiKeyAccountStore>();
        services.AddSingleton<ApiKeyUsageService>();
        services.AddSingleton<MightPulseCache>();
        services.TryAddSingleton<Data.SummaryCache>();
        services.AddSingleton<ApiCallLog>();
        services.AddHostedService(sp => sp.GetRequiredService<ApiCallLog>());
        services.AddSingleton<IMightPulseClientFactory, MightPulseClientFactory>();
        services.AddSingleton<Kingshot_Utils.Features.History.SnapshotRecorder>();
        services.AddSingleton<Storage.StoredResourceStore>();
        services.AddSingleton<Storage.StoredResourceSummary>();
        services.AddSingleton<Storage.BackgroundRefreshQueue>(sp => new Storage.BackgroundRefreshQueue(
            () => sp.GetRequiredService<IMightPulseRefresher>(),
            sp.GetService<ILogger<Storage.BackgroundRefreshQueue>>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<Settings.ISiteSettingsService>(),
            sp.GetService<Storage.StoredResourceStore>(),
            sp.GetService<ApiCallLog>()
        ));
        services.AddSingleton<Storage.VisitorFetchLane>(sp => new Storage.VisitorFetchLane(
            () => sp.GetRequiredService<IMightPulseRefresher>(),
            sp.GetRequiredService<Settings.ISiteSettingsService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<Storage.VisitorFetchLane>>()
        ));
        services.AddHostedService(sp => sp.GetRequiredService<Storage.VisitorFetchLane>());
        services.AddSingleton<Storage.ResourceViews>();
        services.AddHostedService(sp => sp.GetRequiredService<Storage.ResourceViews>());
        services.AddHostedService(sp => sp.GetRequiredService<Storage.BackgroundRefreshQueue>());
        services.AddHostedService<Storage.HomeRefreshJob>();
        services.AddSingleton<Site.SiteRequestLog>();
        services.AddHostedService(sp => sp.GetRequiredService<Site.SiteRequestLog>());
        services.AddHttpClient(Site.MightPulseSiteSource.ClientName);
        services.AddSingleton<Site.IMightPulseSiteSource, Site.MightPulseSiteSource>();
        services.AddSingleton<ResilientMightPulseClient>();
        services.AddSingleton<IMightPulseClient>(sp => sp.GetRequiredService<ResilientMightPulseClient>());
        services.AddSingleton<IMightPulseRefresher>(sp => sp.GetRequiredService<ResilientMightPulseClient>());
        return services;
    }

    /// <summary>
    /// The MightPulse keys the owner manages in admin: the key store the pool reads from, the one-time import of a configured
    /// key, and the tester that checks a key before it is saved (its client redacts the Authorization header from logs).
    /// </summary>
    public static IServiceCollection AddMightPulseKeys(this IServiceCollection services)
    {
        services.AddHttpClient("api-key-test").RedactLoggedHeaders(h => h.Equals("Authorization", StringComparison.OrdinalIgnoreCase));
        services.AddSingleton<ApiKeyStore>();
        services.AddSingleton<IApiKeyStore>(sp => sp.GetRequiredService<ApiKeyStore>());
        services.AddSingleton<ApiKeyImporter>();
        services.AddSingleton<IApiKeyTester, ApiKeyTester>();
        return services;
    }
}
