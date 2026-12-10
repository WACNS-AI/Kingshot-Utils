using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Privacy;

public static class PrivacyServiceCollectionExtensions
{
    /// <summary>
    /// The privacy catalog's services (S8-e): one <see cref="IPrivacyStore"/> per per-user table, the service the Privacy pages read, and the receipt
    /// sweep. <see cref="IOptOutService"/> and the removal list are registered with the site jobs.
    /// </summary>
    public static IServiceCollection AddPrivacy(this IServiceCollection services)
    {
        for (var i = 0; i < UserTableStores.Keys.Count; i++)
        {
            var key = UserTableStores.Keys[i];
            services.AddSingleton<IPrivacyStore>(sp => UserTableStores.Build(sp.GetRequiredService<IMySqlDb>()).First(s => s.Key == key));
        }

        services.AddSingleton<PrivacyService>();
        services.AddSingleton<RemovalReceiptSweep>();
        services.AddHostedService(sp => sp.GetRequiredService<RemovalReceiptSweep>());
        return services;
    }
}
