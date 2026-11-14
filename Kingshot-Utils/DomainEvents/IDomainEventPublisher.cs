namespace Kingshot_Utils.DomainEvents;

public interface IDomainEventPublisher
{
    Task PublishAsync<T>(T e, CancellationToken ct = default)
        where T : IDomainEvent;
}
