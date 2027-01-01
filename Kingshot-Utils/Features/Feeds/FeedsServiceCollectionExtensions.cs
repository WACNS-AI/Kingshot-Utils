namespace Kingshot_Utils.Features.Feeds;

public static class FeedsServiceCollectionExtensions
{
    /// <summary>What the kingdom feeds share (kingdom feeds spec §3): loading on page view, the panels' shared facts and the test read.</summary>
    public static IServiceCollection AddFeeds(this IServiceCollection services)
    {
        services.AddSingleton<FeedPageLoader>();
        services.AddSingleton<FeedProbe>();
        services.AddSingleton<FeedFacts>();
        return services;
    }
}
