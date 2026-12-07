using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.Notifications.Handlers;

public static class AccountNotifications
{
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string RejectedNoNote = "rejected_nonote";

    /// <summary>
    /// The claimant's answer. The owner's note is free text written for this person: it is an inbox-only argument, and push says only that
    /// there is an answer (<see cref="NotifyArgs.PushVariant"/> is empty, so the plain body is used).
    /// </summary>
    public static NotificationIntent ClaimDecided(ClaimDecided e, string? decisionNote)
    {
        var args = new Dictionary<string, object?> { [NotifyArgs.PushVariant] = "" };
        if (e.Approved)
            args[NotifyArgs.Variant] = Approved;
        else if (string.IsNullOrWhiteSpace(decisionNote))
            args[NotifyArgs.Variant] = RejectedNoNote;
        else
        {
            args[NotifyArgs.Variant] = Rejected;
            args[NotifyArgs.InboxOnlyPrefix + "note"] = decisionNote.Trim().TrimEnd('.');
        }

        return new NotificationIntent(
            NotifyTypes.ClaimDecided,
            "claim:" + NotifyRefs.Id(e.ClaimId),
            NotifyScope.User,
            NotifyRefs.Id(e.UserId),
            args,
            "/account",
            null,
            null,
            null
        );
    }

    /// <summary>A player asked to be removed: the owners hear that there is a request, never which player (no governor ID in the message).</summary>
    public static NotificationIntent RemovalRequested(RemovalRequested e) =>
        new(
            NotifyTypes.AdminRemoval,
            "removal:" + NotifyRefs.Id(e.RequestId),
            NotifyScope.Owner,
            null,
            new Dictionary<string, object?>(),
            "/admin/removals",
            null,
            null,
            null
        );

    public static NotificationIntent CodeExpiring(GiftCodeExpiringSoon e)
    {
        var hours = Math.Max(1, (int)Math.Ceiling((e.ExpiresUtc - e.OccurredUtc).TotalHours));
        return new NotificationIntent(
            NotifyTypes.GiftCodeExpiring,
            $"code-exp:{NotifyRefs.Id(e.CodeId)}:{e.LeadHours.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            NotifyScope.Users,
            NotifyRefs.Id(e.CodeId),
            new Dictionary<string, object?> { ["code"] = e.Code, ["item"] = e.Code, ["n"] = hours },
            GiftCodeNotifications.Link,
            null,
            e.ExpiresUtc,
            e.ExpiresUtc
        );
    }
}

/// <summary>The owner decided a claim: one message to the claimant, with the decision note read from the claim (one row).</summary>
public sealed class NotifyOnClaimDecided(INotifier notifier, GovernorClaimStore claims) : IDomainEventHandler<ClaimDecided>
{
    public async Task HandleAsync(ClaimDecided e, CancellationToken ct)
    {
        var note = e.Approved ? null : (await claims.GetAsync(e.ClaimId, ct).ConfigureAwait(false))?.DecisionNote;
        await notifier.PublishAsync(AccountNotifications.ClaimDecided(e, note), ct).ConfigureAwait(false);
    }
}

/// <summary>A removal request was filed: one message for the owners, on the channels they turned on (never an alliance channel).</summary>
public sealed class NotifyOnRemovalRequested(INotifier notifier) : IDomainEventHandler<RemovalRequested>
{
    public Task HandleAsync(RemovalRequested e, CancellationToken ct) => notifier.PublishAsync(AccountNotifications.RemovalRequested(e), ct);
}

/// <summary>A code is close to its end: one message for the people who have not claimed it (the fan-out leaves out those who have).</summary>
public sealed class NotifyOnGiftCodeExpiring(INotifier notifier) : IDomainEventHandler<GiftCodeExpiringSoon>
{
    public Task HandleAsync(GiftCodeExpiringSoon e, CancellationToken ct) => notifier.PublishAsync(AccountNotifications.CodeExpiring(e), ct);
}
