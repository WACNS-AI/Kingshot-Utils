using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Staging;

public static class StagingServiceCollectionExtensions
{
    /// <summary>
    /// The staging switch (read lazily, so test hosts can set it) and its guard in front of every <see cref="IHttpClientFactory"/>
    /// client, whose innermost handler stops following redirects on staging. Clients built by hand around their own handler
    /// (the gift-redeem proxies) wrap it with <see cref="StagingOutboundGuard.Wrap"/>; sign-in providers use <see cref="AddStagingBackchannel{TOptions}"/>.
    /// </summary>
    public static IServiceCollection AddStaging(this IServiceCollection services)
    {
        services.AddSingleton(sp => StagingMode.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
        services.ConfigureHttpClientDefaults(b =>
            b.AddHttpMessageHandler(sp => new StagingOutboundGuard(
                sp.GetRequiredService<StagingMode>(),
                sp.GetService<ILogger<StagingOutboundGuard>>()
            ))
        );
        // A post-configure, so it runs after every client's own choice of primary handler and sees the one actually used.
        services.AddSingleton<IPostConfigureOptions<HttpClientFactoryOptions>>(sp => new PostConfigureOptions<HttpClientFactoryOptions>(
            null,
            o =>
                o.HttpMessageHandlerBuilderActions.Add(b =>
                {
                    if (sp.GetRequiredService<StagingMode>().Enabled)
                        StagingOutboundGuard.StopRedirects(b.PrimaryHandler);
                })
        ));
        return services;
    }

    /// <summary>
    /// A sign-in provider's backchannel (token exchange, user info) builds its own HttpClient, outside the factory: on staging
    /// it gets the guard too. A configure step, so it is in place before the provider's own post-configure builds the client.
    /// </summary>
    public static IServiceCollection AddStagingBackchannel<TOptions>(this IServiceCollection services)
        where TOptions : RemoteAuthenticationOptions
    {
        services.AddSingleton<IConfigureOptions<TOptions>>(sp => new ConfigureNamedOptions<TOptions>(
            null,
            o =>
            {
                var staging = sp.GetRequiredService<StagingMode>();
                if (staging.Enabled)
                    o.BackchannelHttpHandler = StagingOutboundGuard.Wrap(o.BackchannelHttpHandler ?? new SocketsHttpHandler(), staging);
            }
        ));
        return services;
    }
}
