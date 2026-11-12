namespace Kingshot_Utils.DomainEvents;

public interface IDomainEvent
{
    DateTime OccurredUtc { get; }
}
