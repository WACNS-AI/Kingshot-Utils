using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Advisor;

public class AdvisorAccountStoreTests
{
    private static async Task<long> AddUserAsync(IMySqlDb db, int id)
    {
        await db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (@id, 'Adviser', REPEAT('a', 32), UTC_TIMESTAMP(6))",
            new { id }
        );
        return id;
    }

    private static int KingdomOf(string? json) => System.Text.Json.JsonDocument.Parse(json!).RootElement.GetProperty("Kingdom").GetInt32();

    [Fact]
    public async Task Nothing_is_stored_until_the_first_save()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var userId = await AddUserAsync(db, 41);

        Assert.Null(await new AdvisorAccountStore(db).GetJsonAsync(userId));
    }

    [Fact]
    public async Task Saving_twice_keeps_one_row_with_the_latest_account()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var userId = await AddUserAsync(db, 42);
        var other = await AddUserAsync(db, 43);
        var store = new AdvisorAccountStore(db);

        await store.SaveJsonAsync(userId, """{"Kingdom":1}""");
        await store.SaveJsonAsync(other, """{"Kingdom":9}""");
        await store.SaveJsonAsync(userId, """{"Kingdom":2}""");

        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM advisor_accounts"));
        Assert.Equal(2, KingdomOf(await store.GetJsonAsync(userId)));
        Assert.Equal(9, KingdomOf(await store.GetJsonAsync(other)));
    }
}
