using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Notifications.Channels;
using Kingshot_Utils.Features.Notifications.Handlers;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

public static class NotificationsServiceCollectionExtensions
{
    /// <summary>
    /// The notifier core: store, catalog, notifier, fan-out and delivery, the in-app channel, the renderer, the handler for new gift codes and
    /// the three jobs. Other channels (push, Discord) register an <see cref="INotificationChannel"/> and need nothing else here.
    /// </summary>
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddSingleton<INotificationCatalog, NotificationCatalog>();
        services.AddSingleton<NotificationStore>();
        services.AddSingleton<NotifyTypeSettings>();
        services.AddSingleton<INotifyPrivacy, NotifyPrivacy>();
        services.AddSingleton<INotificationChannel, InAppChannel>();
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

        services.AddScoped<IDomainEventHandler<GiftCodePublished>, NotifyOnGiftCodePublished>();

        services.AddSingleton<NotificationFanoutJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationFanoutJob>());
        services.AddSingleton<NotificationDeliveryJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationDeliveryJob>());
        services.AddSingleton<NotificationRetentionJob>();
        services.AddHostedService(sp => sp.GetRequiredService<NotificationRetentionJob>());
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
