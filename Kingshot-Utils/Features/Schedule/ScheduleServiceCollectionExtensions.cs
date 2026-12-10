namespace Kingshot_Utils.Features.Schedule;

public static class ScheduleServiceCollectionExtensions
{
    /// <summary>The merged schedule: one source per kind and <see cref="IScheduleService"/>. Every limit is a catalog setting of the <c>schedule</c> group.</summary>
    public static IServiceCollection AddSchedule(this IServiceCollection services)
    {
        services.AddSingleton<ScheduleMappingStore>();
        services.AddSingleton<MappingApiEventTypeResolver>();
        services.AddSingleton<IApiEventTypeResolver>(sp => sp.GetRequiredService<MappingApiEventTypeResolver>());
        services.AddSingleton<IScheduleMappingQueue, ScheduleMappingQueue>();
        services.AddSingleton<IScheduleSource, ApiEventsSource>();
        services.AddSingleton<IScheduleSource, OwnerEventsSource>();
        services.AddSingleton<IScheduleSource, BearHuntSource>();
        services.AddSingleton<IScheduleSource, KvkDaysSource>();
        services.AddSingleton<IScheduleSource, DailyResetSource>();
        services.AddSingleton<IScheduleService, ScheduleService>();
        services.AddScoped<SchedulePageService>();
        services.AddSingleton<ScheduleFetchService>();
        services.AddSingleton<ScheduleMappingJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ScheduleMappingJob>());
        services.AddSingleton<ScheduleReminderJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ScheduleReminderJob>());
        return services;
    }
}
