using System.Xml.Linq;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Data;

/// <summary>Data Protection keys live in MySQL, so a restart or a recreated container keeps cookies and antiforgery valid.</summary>
public class DataProtectionKeysTests
{
    private static ServiceProvider SecondInstance(IMySqlDb db)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db);
        services.AddSingleton(
            Kingshot_Utils.Secrets.MasterKey.FromConfiguration(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["Secrets:MasterKey"] = SiteFactory.TestMasterKey })
                    .Build()
            )
        );
        services.AddMySqlDataProtection();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Keys_written_by_the_app_are_read_by_a_second_instance_and_payload_round_trips()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();

        var payload = f.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test-purpose").Protect("owner-session");
        Assert.True(await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM data_protection_keys") >= 1);

        using var second = SecondInstance(db);
        var roundTrip = second.GetRequiredService<IDataProtectionProvider>().CreateProtector("test-purpose").Unprotect(payload);
        Assert.Equal("owner-session", roundTrip);
    }

    [Fact]
    public async Task Repository_stores_and_returns_elements_with_their_friendly_name()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var element = new XElement("key", new XAttribute("id", "abc"), new XElement("note", "سلام"));

        new MySqlXmlRepository(db).StoreElement(element, "key-abc");
        var all = new MySqlXmlRepository(db).GetAllElements();

        var read = Assert.Single(all, e => (string?)e.Attribute("id") == "abc");
        Assert.Equal("سلام", read.Element("note")!.Value);
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM data_protection_keys WHERE friendly_name = @n", new { n = "key-abc" })
        );
    }

    [Fact]
    public async Task Table_uses_utf8mb4_0900()
    {
        using var f = new SiteFactory();
        var collation = await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<string>(
                "SELECT table_collation FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'data_protection_keys'"
            );
        Assert.Equal("utf8mb4_0900_ai_ci", collation);
    }
}
