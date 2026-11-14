using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.DomainEvents;

public class PublisherTests
{
    private sealed record TestEvent(DateTime OccurredUtc) : IDomainEvent;

    private sealed class Recorder
    {
        public int Received;
        public string? SiteName;
    }

    private sealed class ThrowingHandler : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent e, CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    private sealed class RecordingHandler(Recorder recorder) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent e, CancellationToken ct)
        {
            recorder.Received++;
            return Task.CompletedTask;
        }
    }

    private sealed class SettingsRecordingHandler(Recorder recorder) : IDomainEventHandler<SiteSettingsChanged>
    {
        public Task HandleAsync(SiteSettingsChanged e, CancellationToken ct)
        {
            recorder.Received++;
            recorder.SiteName = e.Settings.SiteName;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Publish_invokes_all_handlers_and_survives_a_throwing_one()
    {
        var recorder = new Recorder();
        var services = new ServiceCollection()
            .AddSingleton(recorder)
            .AddScoped<IDomainEventHandler<TestEvent>, ThrowingHandler>()
            .AddScoped<IDomainEventHandler<TestEvent>, RecordingHandler>()
            .BuildServiceProvider();
        var publisher = new InProcessDomainEventPublisher(
            services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<InProcessDomainEventPublisher>.Instance
        );

        await publisher.PublishAsync(new TestEvent(DateTime.UtcNow));

        Assert.Equal(1, recorder.Received);
    }

    [Fact]
    public async Task Saving_settings_publishes_SiteSettingsChanged()
    {
        var recorder = new Recorder();
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton(recorder);
            s.AddScoped<IDomainEventHandler<SiteSettingsChanged>, SettingsRecordingHandler>();
        });

        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { SiteName = "Renamed" });

        Assert.Equal(1, recorder.Received);
        Assert.Equal("Renamed", recorder.SiteName);
    }
}
