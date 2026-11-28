using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Settings;

public class SiteSettingsServiceTests
{
    [Fact]
    public async Task ASecondNodeSeesSettingsAfterTheCacheExpires()
    {
        using var factory = new SiteFactory();
        var db = factory.Services.GetRequiredService<IMySqlDb>();
        var events = factory.Services.GetRequiredService<IDomainEventPublisher>();
        var clock = new FakeTimeProvider();
        var first = new SiteSettingsService(db, events, clock);
        var second = new SiteSettingsService(db, events, clock);

        Assert.False((await second.GetAsync()).RequireSignIn);
        await first.SaveAsync(new SiteSettings { RequireSignIn = true, CrawlerEnabled = false });
        Assert.False((await second.GetAsync()).RequireSignIn);

        clock.Advance(SiteSettingsService.CacheLifetime);
        Assert.True((await second.GetAsync()).RequireSignIn);
    }

    [Fact]
    public async Task Get_returns_defaults_when_nothing_saved()
    {
        using var f = new SiteFactory();
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

        Assert.Equal("Kingdom Command", s.SiteName);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
        Assert.Equal(3000, s.InteractiveDailyReserve);
        Assert.False(s.CachedOnlyMode);
    }

    [Fact]
    public async Task Save_then_get_round_trips_through_a_fresh_service()
    {
        using var f = new SiteFactory();
        var svc = f.Services.GetRequiredService<ISiteSettingsService>();
        await svc.SaveAsync(
            new SiteSettings
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "AbC",
                Banner = "KvK الجمعة",
            }
        );

        var fresh = new SiteSettingsService(
            f.Services.GetRequiredService<IMySqlDb>(),
            f.Services.GetRequiredService<IDomainEventPublisher>()
        );
        var s = await fresh.GetAsync();

        Assert.Equal(1241, s.HomeKingdomId);
        Assert.Equal("AbC", s.HomeAllianceTag);
        Assert.Equal("KvK الجمعة", s.Banner);
    }

    [Fact]
    public async Task Unknown_and_missing_properties_fall_back_to_defaults()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Custom","somethingNew":42}""" }
        );

        var s = await new SiteSettingsService(db, f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal("Custom", s.SiteName);
        Assert.Equal(3000, s.InteractiveDailyReserve);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
    }
}
