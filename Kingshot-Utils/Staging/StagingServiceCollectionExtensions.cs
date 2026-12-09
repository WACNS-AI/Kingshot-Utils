namespace Kingshot_Utils.Staging;

public static class StagingServiceCollectionExtensions
{
    /// <summary>
    /// The staging switch (read lazily, so test hosts can set it) and its guard in front of every <see cref="IHttpClientFactory"/>
    /// client. Clients built by hand around their own handler (the gift-redeem proxies) wrap it with <see cref="StagingOutboundGuard.Wrap"/>.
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
        return services;
    }
}
