using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse;

public static class MightPulseServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MightPulse stack: options, the (transient) typed HttpClient with the Authorization
    /// header redacted from logs, singleton governor/breaker/cache, and IMightPulseClient as a
    /// <see cref="ResilientMightPulseClient"/>. Each resolved client wires the singleton governor to the
    /// rate-limit headers of the raw client instance it wraps.
    /// </summary>
    public static IServiceCollection AddMightPulse(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MightPulseOptions>(configuration.GetSection(MightPulseOptions.SectionName));
        services.AddHttpClient<MightPulseHttpClient>((sp, http) =>
            {
                http.Timeout = sp.GetRequiredService<IOptions<MightPulseOptions>>().Value.Timeout;
            })
            .RedactLoggedHeaders(h => h.Equals("Authorization", StringComparison.OrdinalIgnoreCase));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<QuotaGovernor>();
        services.AddSingleton(sp => new CircuitBreaker(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<MightPulseCache>();
        services.AddTransient<IMightPulseClient>(sp =>
        {
            var governor = sp.GetRequiredService<QuotaGovernor>();
            var raw = sp.GetRequiredService<MightPulseHttpClient>();
            raw.RateLimitObserved += governor.Observe;
            return ActivatorUtilities.CreateInstance<ResilientMightPulseClient>(sp, (IMightPulseClient)raw);
        });
        return services;
    }
}
