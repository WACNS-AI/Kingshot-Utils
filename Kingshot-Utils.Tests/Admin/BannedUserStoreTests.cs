using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class BannedUserStoreTests
{
    private static Task AddUserAsync(IMySqlDb db, int id, string name, string? bannedUtc) =>
        db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc, banned_utc) VALUES (@id, @name, REPEAT('a', 32), UTC_TIMESTAMP(6), @bannedUtc)",
            new
            {
                id,
                name,
                bannedUtc,
            }
        );

    [Fact]
    public async Task Nobody_is_listed_while_no_account_is_banned()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await AddUserAsync(db, 51, "Free", null);

        Assert.Empty(await new BannedUserStore(db).ListAsync());
    }

    [Fact]
    public async Task Only_banned_accounts_are_listed_most_recent_first_with_a_utc_time()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await AddUserAsync(db, 52, "Older", "2026-01-02 03:04:05.000000");
        await AddUserAsync(db, 53, "Free", null);
        await AddUserAsync(db, 54, "Newer", "2026-03-04 05:06:07.000000");

        var banned = await new BannedUserStore(db).ListAsync();

        Assert.Equal(["Newer", "Older"], banned.Select(b => b.DisplayName));
        Assert.Equal([54L, 52L], banned.Select(b => b.Id));
        Assert.All(banned, b => Assert.Equal(DateTimeKind.Utc, b.BannedUtc.Kind));
        Assert.Equal(new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc), banned[0].BannedUtc);
    }
}
