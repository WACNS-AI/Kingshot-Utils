using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.Intel.Changes;

public static class ChangesServiceCollectionExtensions
{
    /// <summary>Change detection and the change feed (spec S4-a): the store, the detection job, the opt-out handler and the reader. Makes no MightPulse call, so it registers no quota consumer.</summary>
    public static IServiceCollection AddChanges(this IServiceCollection services)
    {
        services.AddSingleton<ChangeStore>();
        services.AddSingleton<ChangeDetectionJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ChangeDetectionJob>());
        services.AddSingleton<IDomainEventHandler<PlayerOptedOut>, IntelOptOutHandler>();
        services.AddScoped<IChangeFeed, ChangeFeed>();
        return services;
    }
}
