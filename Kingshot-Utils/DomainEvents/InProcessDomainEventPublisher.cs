namespace Kingshot_Utils.DomainEvents;

/// <summary>Resolves every handler for the event from a fresh DI scope and awaits each in turn; a failing handler is logged and skipped.</summary>
public sealed class InProcessDomainEventPublisher(IServiceScopeFactory scopes, ILogger<InProcessDomainEventPublisher> logger)
    : IDomainEventPublisher
{
    public async Task PublishAsync<T>(T e, CancellationToken ct = default)
        where T : IDomainEvent
    {
        using var scope = scopes.CreateScope();
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<T>>())
        {
            try
            {
                await handler.HandleAsync(e, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Domain event handler {Handler} failed for {Event}", handler.GetType().Name, typeof(T).Name);
            }
        }
    }
}
