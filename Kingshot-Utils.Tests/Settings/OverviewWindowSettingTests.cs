using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Settings;

public class OverviewWindowSettingTests
{
    [Fact]
    public void Default_is_24_hours_and_bounds_are_1_to_720()
    {
        Assert.Equal(24, new SiteSettings().OverviewWindowHours);
        Assert.Equal(1, SiteSettings.MinOverviewWindowHours);
        Assert.Equal(720, SiteSettings.MaxOverviewWindowHours);
    }

    [Fact]
    public async Task Stored_settings_without_the_field_get_24()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"X"}""" }
        );

        var s = await new SiteSettingsService(
            db,
            f.Services.GetRequiredService<IDomainEventPublisher>()
        ).GetAsync();

        Assert.Equal(24, s.OverviewWindowHours);
    }
}
