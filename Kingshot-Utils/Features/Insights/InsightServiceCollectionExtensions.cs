namespace Kingshot_Utils.Features.Insights;

public static class InsightServiceCollectionExtensions
{
    /// <summary>The insight engine (spec S2-3): the store, loader, engine and the daily baseline job. Makes no MightPulse call, so it registers no quota consumer.</summary>
    public static IServiceCollection AddInsights(this IServiceCollection services)
    {
        services.AddSingleton<InsightStore>();
        services.AddSingleton<IInsightPrivacy, RemovalListInsightPrivacy>();
        services.AddSingleton<InsightSeriesLoader>();
        services.AddSingleton<IInsightEngine, InsightEngine>();
        services.AddSingleton<InsightBaselineJob>();
        services.AddHostedService(sp => sp.GetRequiredService<InsightBaselineJob>());
        return services;
    }
}
