namespace Kingshot_Utils.Features.Search;

public static class SearchServiceCollectionExtensions
{
    /// <summary>
    /// The unified search behind the spotlight and the Intel page. Scoped: it reads who is asking (the owner sees the admin pages, a visitor's gates differ).
    /// Recents and kingdom previews read stored data only.
    /// </summary>
    public static IServiceCollection AddSiteSearch(this IServiceCollection services)
    {
        services.AddSingleton<KingdomPreviews>();
        services.AddSingleton<RecentSearches>();
        services.AddScoped<UnifiedSearch>();
        services.AddScoped<IUnifiedSearch>(sp => sp.GetRequiredService<UnifiedSearch>());
        return services;
    }
}
