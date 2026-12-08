using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Events;

public static class EventsServiceCollectionExtensions
{
    /// <summary>Event sign-ups and the game calendar: owner-defined types, events (one-off or from a repeat rule), sign-ups.</summary>
    public static IServiceCollection AddEvents(this IServiceCollection services)
    {
        services.AddSingleton<EventTypeStore>();
        services.AddSingleton<EventStore>();
        services.AddSingleton<SignupService>();
        services.AddSingleton<LineupService>();
        services.AddSingleton<ISignupsQuery, SignupsQuery>();
        services.AddSingleton<GameCalendarService>();
        services.AddSingleton<EventScheduleJob>();
        services.AddHostedService(sp => sp.GetRequiredService<EventScheduleJob>());
        services.AddSingleton<WaitlistSweepJob>();
        services.AddHostedService(sp => sp.GetRequiredService<WaitlistSweepJob>());
        services.AddScoped<EventsService>();
        return services;
    }
}
