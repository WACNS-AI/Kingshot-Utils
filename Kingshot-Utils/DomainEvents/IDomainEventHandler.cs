namespace Kingshot_Utils.DomainEvents;

public interface IDomainEventHandler<in T>
    where T : IDomainEvent
{
    Task HandleAsync(T e, CancellationToken ct);
}
