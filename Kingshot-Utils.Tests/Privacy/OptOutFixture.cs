using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>One site (one copy of the test database) shared by the opt-out tests, which use a governor ID of their own each.</summary>
public sealed class OptOutFixture : IDisposable
{
    public SiteFactory Site { get; }
    public OptOutBag Bag { get; } = new();

    public OptOutFixture()
    {
        Site = TestSignInStartupFilter.UseTestSignIn(new SiteFactory()).ConfigureTestServices(s =>
        {
            s.AddSingleton(Bag);
            s.AddTransient<IDomainEventHandler<Kingshot_Utils.Features.SitePages.RemovalRequested>, OptOutRec<Kingshot_Utils.Features.SitePages.RemovalRequested>>();
            s.AddTransient<IDomainEventHandler<Kingshot_Utils.Features.SitePages.PlayerOptedOut>, OptOutRec<Kingshot_Utils.Features.SitePages.PlayerOptedOut>>();
            s.AddTransient<IDomainEventHandler<Kingshot_Utils.Features.SitePages.PlayerOptOutReverted>, OptOutRec<Kingshot_Utils.Features.SitePages.PlayerOptOutReverted>>();
            s.AddSingleton<ILoggerProvider>(new OptOutCapture(Bag));
        });
    }

    public void Dispose() => Site.Dispose();
}

public sealed class OptOutBag
{
    public List<IDomainEvent> Events { get; } = [];
    public List<string> Logs { get; } = [];
}

public sealed class OptOutRec<T>(OptOutBag bag) : IDomainEventHandler<T>
    where T : IDomainEvent
{
    public Task HandleAsync(T e, CancellationToken ct)
    {
        lock (bag.Events)
            bag.Events.Add(e);
        return Task.CompletedTask;
    }
}

public sealed class OptOutCapture(OptOutBag bag) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Sink(bag);

    public void Dispose() { }

    private sealed class Sink(OptOutBag bag) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (bag.Logs)
                bag.Logs.Add(formatter(state, exception) + exception);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class OptOutCollection : ICollectionFixture<OptOutFixture>
{
    public const string Name = "OptOut";
}
