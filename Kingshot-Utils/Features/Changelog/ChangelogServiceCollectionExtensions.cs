using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Changelog;

public static class ChangelogServiceCollectionExtensions
{
    /// <summary>The changelog page, its admin page, the "new" dots and the job that announces scheduled entries.</summary>
    public static IServiceCollection AddChangelog(this IServiceCollection services)
    {
        services.AddSingleton<ChangelogStore>();
        services.AddSingleton<NavSeenStore>();
        services.AddSingleton<ChangelogWindow>();
        services.AddSingleton<IDomainEventHandler<ChangelogEntryPublished>>(sp => sp.GetRequiredService<ChangelogWindow>());
        services.AddSingleton<ChangelogService>();
        services.AddSingleton<NavDots>();
        services.AddSingleton<ChangelogPublishJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ChangelogPublishJob>());
        return services;
    }
}
