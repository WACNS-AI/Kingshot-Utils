using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Me;

public static class MeServiceCollectionExtensions
{
    /// <summary>The Me context, its snapshot cache (and the events that drop it), the saved locale and the verification sweep.</summary>
    public static IServiceCollection AddMeContext(this IServiceCollection services)
    {
        services.AddSingleton<UserLocaleStore>();
        services.AddSingleton<MeSnapshotCache>();
        services.AddSingleton<IDomainEventHandler<GovernorLinked>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddSingleton<IDomainEventHandler<GovernorUnlinked>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddSingleton<IDomainEventHandler<GovernorVerified>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddSingleton<IDomainEventHandler<GovernorVerificationRevoked>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddSingleton<IDomainEventHandler<UserLocaleChanged>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddSingleton<IDomainEventHandler<SiteSettingsChanged>>(sp => sp.GetRequiredService<MeSnapshotCache>());
        services.AddScoped<IMeAccessor, MeAccessor>();
        services.AddSingleton<GovernorVerificationSweep>();
        services.AddHostedService(sp => sp.GetRequiredService<GovernorVerificationSweep>());
        return services;
    }
}
