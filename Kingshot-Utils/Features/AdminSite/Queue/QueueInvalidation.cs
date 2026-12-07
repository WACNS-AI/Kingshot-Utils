using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>Drops the cached queue when something it shows changes (a privacy request arrives, a gift code is published). Other nodes catch up within the cache time.</summary>
public sealed class QueueInvalidation(INeedsYouService queue) : IDomainEventHandler<RemovalRequested>, IDomainEventHandler<GiftCodePublished>
{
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
