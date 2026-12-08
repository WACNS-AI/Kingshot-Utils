using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Events;

/// <summary>Collects the domain events raised during a test.</summary>
public sealed class RaisedEvents
{
    public List<IDomainEvent> All { get; } = [];
}

public sealed class Collect<T>(RaisedEvents raised) : IDomainEventHandler<T>
    where T : IDomainEvent
{
    public Task HandleAsync(T e, CancellationToken ct)
    {
        lock (raised.All)
            raised.All.Add(e);
        return Task.CompletedTask;
    }
}

/// <summary>A site with jobs off, a fake MightPulse, a controllable clock and a home kingdom 1241 / alliance NAM.</summary>
public sealed class EventsEnv : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    public FakeMightPulseClient MightPulse { get; } = new();
    public FakeTimeProvider Clock { get; } = new(T0);
    public RaisedEvents Raised { get; } = new();
    public SiteFactory Site { get; }

    public EventsEnv(bool testSignIn = false)
    {
        Site = new SiteFactory()
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(Clock);
                s.AddSingleton<IMightPulseClient>(MightPulse);
                s.AddSingleton(Raised);
                s.AddScoped<IDomainEventHandler<EventScheduled>, Collect<EventScheduled>>();
                s.AddScoped<IDomainEventHandler<EventStartingSoon>, Collect<EventStartingSoon>>();
                s.AddScoped<IDomainEventHandler<LineupPublished>, Collect<LineupPublished>>();
                s.AddScoped<IDomainEventHandler<EventRescheduled>, Collect<EventRescheduled>>();
                s.AddScoped<IDomainEventHandler<ScheduleItemStartingSoon>, Collect<ScheduleItemStartingSoon>>();
                s.AddScoped<IDomainEventHandler<KvkDayEnded>, Collect<KvkDayEnded>>();
                s.AddScoped<IDomainEventHandler<UnmappedApiEventSeen>, Collect<UnmappedApiEventSeen>>();
                s.AddScoped<IDomainEventHandler<SignupPromoted>, Collect<SignupPromoted>>();
                s.AddScoped<IDomainEventHandler<SignupWaitlisted>, Collect<SignupWaitlisted>>();
            });
        if (testSignIn)
            Site = TestSignInStartupFilter.UseTestSignIn(Site);
        _ = Site.Server;
    }

    public T Get<T>()
        where T : notnull => Site.Services.GetRequiredService<T>();

    public DateTime Now => Clock.GetUtcNow().UtcDateTime;
    public EventTypeStore Types => Get<EventTypeStore>();
    public EventStore Events => Get<EventStore>();
    public SignupService Signups => Get<SignupService>();
    public IMySqlDb Db => Get<IMySqlDb>();

    public async Task Configure(Func<SiteSettings, SiteSettings> change)
    {
        var settings = Get<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    public Task Home() => Configure(s => s with { HomeKingdomId = 1241, HomeAllianceTag = "NAM" });

    public async Task<EventType> TypeAsync(string slug = "swordland-showdown") => (await Types.FindBySlugAsync(slug))!;

    /// <summary>An event of <paramref name="slug"/> starting <paramref name="inHours"/> hours from now.</summary>
    public async Task<EventInstance> EventAsync(string slug = "swordland-showdown", double inHours = 48) =>
        (await Events.CreateAsync(await TypeAsync(slug), Now.AddHours(inHours), null, false))!;

    public void KnowPlayer(string governorId, long kid = 1241, string? tag = "NAM", string name = "Hero", long power = 1_000_000) =>
        MightPulse.Players[governorId] = new MightPulseResult<PlayerDto>(
            MightPulseStatus.Ok,
            new PlayerDto
            {
                GovernorId = long.Parse(governorId),
                Player = new PlayerBaseDto
                {
                    GovernorId = long.Parse(governorId),
                    NickName = name,
                    Kid = kid,
                    Power = power,
                    Alliance = tag is null ? null : new PlayerAllianceDto { Abbr = tag },
                },
            }
        );

    public EventScheduleJob NewJob() => new(Types, Events, Get<IDomainEventPublisher>(), Get<ISiteSettingsService>(), Clock);

    public void Dispose() => Site.Dispose();
}
