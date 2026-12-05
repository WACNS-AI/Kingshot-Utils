namespace Kingshot_Utils.Features.Search;

public static class SearchServiceCollectionExtensions
{
    /// <summary>The site-wide search behind the spotlight and <c>/search</c>. Scoped: it reads who is asking (the owner sees the admin page).</summary>
    public static IServiceCollection AddSiteSearch(this IServiceCollection services) => services.AddScoped<SiteSearch>();
}
