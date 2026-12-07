using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications.Handlers;

/// <summary>The one message of "a new gift code": built here for the live event and for the reconcile sweep, so both write the same row.</summary>
public static class GiftCodeNotifications
{
    public const string Link = "/gift-codes";

    public static NotificationIntent NewCode(long codeId, string code, DateTime? expiresUtc) =>
        new(
            NotifyTypes.GiftCodeNew,
            DedupeKey(codeId),
            NotifyScope.Users,
            codeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new Dictionary<string, object?> { ["code"] = code, ["item"] = code },
            Link,
            null,
            expiresUtc,
            expiresUtc
        );

    public static string DedupeKey(long codeId) => "code:" + codeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// A code was published: one message, nothing else (the fan-out job finds the people). Runs beside the existing <c>QueueOnGiftCodePublished</c>;
/// the two are independent, and a failure in one is logged by the publisher while the other still runs.
/// </summary>
public sealed class NotifyOnGiftCodePublished(INotifier notifier) : IDomainEventHandler<GiftCodePublished>
{
    public Task HandleAsync(GiftCodePublished e, CancellationToken ct) =>
        notifier.PublishAsync(GiftCodeNotifications.NewCode(e.CodeId, e.Code, e.ExpiresUtc), ct);
}

/// <summary>
/// The in-process event is lost when the site restarts between the database commit and the handler. For the alert people rely on most, a
/// sweep publishes the "new code" message for active codes published lately that have none; the unique key makes a race with the real
/// handler harmless.
/// </summary>
public sealed class GiftCodeReconciler(NotificationStore store, INotifier notifier, ISettings settings, TimeProvider time)
{
    public const int PerSweep = 100;

    /// <summary>One sweep; returns how many messages it published.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var minutes = await settings.GetAsync(NotifySettings.GiftCodeReconcileMinutes, ct).ConfigureAwait(false);
        if (minutes <= 0)
            return 0;
        var now = time.GetUtcNow().UtcDateTime;
        var since = now.AddMinutes(-minutes);
        var published = 0;
        foreach (var missed in await store.CodesWithoutMessageAsync(since, now, PerSweep, ct).ConfigureAwait(false))
            if ((await notifier.PublishAsync(GiftCodeNotifications.NewCode(missed.CodeId, missed.Code, missed.ExpiresUtc), ct).ConfigureAwait(false)).Created)
                published++;
        return published;
    }
}
