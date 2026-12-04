namespace Kingshot_Utils.Features.Images;

public static class ImagesServiceCollectionExtensions
{
    /// <summary>Game images are stored in the database and served from /img/&lt;hash&gt;; browsers never load them from elsewhere.</summary>
    public static IServiceCollection AddImages(this IServiceCollection services)
    {
        services
            .AddHttpClient(Kingshot_Utils.Features.Images.ImageStore.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<Kingshot_Utils.Features.Images.ImageStore>();
        services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Features.Images.ImageStore>());
        return services;
    }
}
