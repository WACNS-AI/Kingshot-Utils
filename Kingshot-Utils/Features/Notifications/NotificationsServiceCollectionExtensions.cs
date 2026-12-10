using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Notifications.Channels;
using Kingshot_Utils.Features.Notifications.Handlers;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

public static class NotificationsServiceCollectionExtensions
{
    /// <summary>
    /// The notifier core: store, catalog, notifier, fan-out and delivery, the in-app channel, the renderer, the handlers of the domain events, the audience
    /// readers of the source-driven types and the four jobs. Other channels (push, Discord) register an <see cref="INotificationChannel"/> and need nothing else here.
    /// </summary>
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddSingleton<INotificationCatalog, NotificationCatalog>();
        services.AddSingleton<NotificationStore>();
        services.AddSingleton<InboxStore>();
        services.AddSingleton<IInboxCounter, InboxCounter>();
        services.AddSingleton<InboxService>();
        services.AddScoped<NotifyPreferences>();
        services.AddSingleton<NotifyTypeSettings>();
        services.AddSingleton<INotifyPrivacy, NotifyPrivacy>();
        services.AddSingleton<INotificationChannel, InAppChannel>();

        // Web push (S6-4): the in-house sender, the keys, the device store and the channel.
        services.AddSingleton<PushKeyService>();
        services.AddSingleton<PushSubscriptionStore>();
        services.AddSingleton<PushRateGate>();
        // The page script posts with the antiforgery token in this header (spec 6.8); forms keep using the hidden field.
        services.AddAntiforgery(o => o.HeaderName = Controllers.PushController.AntiforgeryHeader);
        services.AddSingleton<IWebPushSender, WebPushSender>();
        services.AddSingleton<PushChannel>();
        services.AddSingleton<INotificationChannel>(sp => sp.GetRequiredService<PushChannel>());
        services.AddSingleton<NotificationRouting>();
        services.AddSingleton<INotificationRenderer, NotificationRenderer>();
        services.AddSingleton<INotifier, Notifier>();
        services.AddSingleton<NotificationFanout>();
        services.AddSingleton<NotificationDelivery>();
        services.AddSingleton<GiftCodeReconciler>();

        // Outgoing posts of the push and Discord channels: no redirects, no request log lines (the address is the secret), the owner's timeout.
        foreach (var name in OutgoingClients.Names)
            services
                .AddHttpClient(name)
                .RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
                .ConfigureHttpClient((sp, c) => c.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<ISettings>().Current(NotifySettings.HttpTimeoutSeconds)));

        // The people a source-driven type goes to (sign-ups, lineup slots, hunt entries) are read from the source when the message is fanned out.
        services.AddSingleton<NotifyAudienceStore>();
        services.AddSingleton<INotificationAudience, EventNewAudience>();
        services.AddSingleton<INotificationAudience, ScheduleStartingAudience>();
        services.AddSingleton<INotificationAudience, LineupAudience>();
        services.AddSingleton<INotificationAudience, BearResultsAudience>();

        services.AddScoped<IDomainEventHandler<GiftCodePublished>, NotifyOnGiftCodePublished>();
        services.AddScoped<IDomainEventHandler<GiftCodeExpiringSoon>, NotifyOnGiftCodeExpiring>();
        services.AddScoped<IDomainEventHandler<EventScheduled>, NotifyOnEventScheduled>();
        services.AddScoped<IDomainEventHandler<EventStartingSoon>, NotifyOnEventStartingSoon>();
        services.AddScoped<IDomainEventHandler<LineupPublished>, NotifyOnLineupPublished>();
        services.AddScoped<IDomainEventHandler<BearHuntResultsSaved>, NotifyOnBearHuntResults>();
        services.AddScoped<IDomainEventHandler<RemovalRequested>, NotifyOnRemovalRequested>();
        services.AddScoped<IDomainEventHandler<ClaimDecided>, NotifyOnClaimDecided>();

        services.AddSingleton<NotificationFanoutJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationFanoutJob>());
        services.AddSingleton<NotificationDeliveryJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationDeliveryJob>());
        services.AddSingleton<NotificationRetentionJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationRetentionJob>());
        services.AddSingleton<GiftCodeExpiryReminderJob>();
        services.AddHostedService(sp => sp.GetRequiredService<GiftCodeExpiryReminderJob>());
        return services;
    }
}

/// <summary>The named HTTP clients that carry secrets in their addresses (push endpoints, Discord webhook tokens).</summary>
public static class OutgoingClients
{
    public const string Push = "push";
    public const string Discord = "discord";

    public static readonly IReadOnlyList<string> Names = [Push, Discord];
}
