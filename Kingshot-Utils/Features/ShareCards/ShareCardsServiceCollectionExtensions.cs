using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.ShareCards;

public static class ShareCardsServiceCollectionExtensions
{
    public static IServiceCollection AddShareCards(this IServiceCollection services)
    {
        services.AddSingleton<ShareCardRenderer>(_ => new ShareCardRenderer());
        services.AddSingleton<IShareCardPainter>(sp => sp.GetRequiredService<ShareCardRenderer>());
        services.AddSingleton<ShareCardProducer>();
        // The temp folder, not the app folder: the container runs as a non-root user that cannot write beside the binaries.
        services.AddSingleton(sp => new ShareCardCache(Path.Combine(Path.GetTempPath(), "kingshot-og"), sp.GetRequiredService<TimeProvider>(), sp.GetService<ILogger<ShareCardCache>>()));
        services.AddSingleton<IShareCardSource, SearchShareCardSource>();
        services.AddSingleton<IShareCardGate, AnonymousShareCardGate>();
        return services;
    }
}
