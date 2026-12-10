namespace Kingshot_Utils.Features.FeatureUse;

public static class FeatureUseServiceCollectionExtensions
{
    /// <summary>The feature-use counters (K4a): the in-memory counter and its saver, and the store the admin page reads.</summary>
    public static IServiceCollection AddFeatureUse(this IServiceCollection services)
    {
        services.AddSingleton<FeatureUseCounter>();
        services.AddHostedService(sp => sp.GetRequiredService<FeatureUseCounter>());
        services.AddSingleton<FeatureUseStore>();
        return services;
    }
}
