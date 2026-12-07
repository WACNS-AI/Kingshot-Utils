using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Verification;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>Drops the cached queue when something it shows changes (a privacy request arrives, a gift code is published, a claim is filed or a verification attempt needs a look or ends). Other nodes catch up within the cache time.</summary>
public sealed class QueueInvalidation(INeedsYouService queue)
    : IDomainEventHandler<RemovalRequested>,
        IDomainEventHandler<GiftCodePublished>,
        IDomainEventHandler<ClaimFiled>,
        IDomainEventHandler<VerificationNeedsReview>,
        IDomainEventHandler<VerificationAttemptPassed>,
        IDomainEventHandler<VerificationAttemptFailed>
{
    public Task HandleAsync(ClaimFiled e, CancellationToken ct) => Drop();

    public Task HandleAsync(VerificationNeedsReview e, CancellationToken ct) => Drop();

    public Task HandleAsync(VerificationAttemptPassed e, CancellationToken ct) => Drop();

    public Task HandleAsync(VerificationAttemptFailed e, CancellationToken ct) => Drop();

    private Task Drop()
    {
        queue.Invalidate();
        return Task.CompletedTask;
    }

    public Task HandleAsync(RemovalRequested e, CancellationToken ct)
    {
        queue.Invalidate();
        return Task.CompletedTask;
    }

    public Task HandleAsync(GiftCodePublished e, CancellationToken ct)
    {
        queue.Invalidate();
        return Task.CompletedTask;
    }
}
