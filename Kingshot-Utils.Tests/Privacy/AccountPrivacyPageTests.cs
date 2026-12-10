using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>/account/privacy (S8-e): what the site holds about the signed-in user, and the one-click clears.</summary>
public sealed class AccountPrivacyPageTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    private static Task AddRecentAsync(SiteFactory f, long userId, string key) =>
        f.Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO user_recent_search (user_id, kind, ref_key, label, used_utc) VALUES (@userId, 'player', @key, 'A name', UTC_TIMESTAMP(6))",
                new { userId, key }
            );

    private static async Task<long> CountRecentAsync(SiteFactory f, long userId) =>
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_recent_search WHERE user_id = @userId", new { userId });

    [Fact]
    public async Task A_visitor_who_is_not_signed_in_goes_to_sign_in_and_back()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/account/privacy");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin?returnUrl=%2Faccount%2Fprivacy", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_page_lists_the_stores_with_counts_and_is_never_cached()
    {
        using var f = NewFactory();
        var session = await UserSession.SignedInAsync(f, Id("Google", "my-data-list"));
        await AddRecentAsync(f, session.UserId!.Value, "1");
        await AddRecentAsync(f, session.UserId!.Value, "2");

        var res = await session.GetAsync("/account/privacy");
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.Contains("data-my-store=\"user_recent_search\"", html);
        Assert.Contains("data-my-store=\"users\"", html);
        Assert.Contains("data-my-clear", html);
        Assert.Contains("data-my-manage", html);
        Assert.Contains("data-my-player", html);
    }

    [Fact]
    public async Task Clearing_a_store_deletes_only_this_users_rows_and_says_how_many()
    {
        using var f = NewFactory();
        var me = await UserSession.SignedInAsync(f, Id("Google", "my-data-clear-a"));
        var other = await UserSession.SignedInAsync(f, Id("Google", "my-data-clear-b"));
        await AddRecentAsync(f, me.UserId!.Value, "1");
        await AddRecentAsync(f, me.UserId!.Value, "2");
        await AddRecentAsync(f, other.UserId!.Value, "1");

        var res = await me.PostFormAsync("/account/privacy", "/account/privacy/clear/user_recent_search");

        Assert.Equal("/account/privacy?cleared=user_recent_search&n=2", res.Headers.Location!.OriginalString);
        Assert.Equal(0, await CountRecentAsync(f, me.UserId!.Value));
        Assert.Equal(1, await CountRecentAsync(f, other.UserId!.Value));
        var html = await Body(await me.GetAsync(res.Headers.Location.OriginalString));
        Assert.Contains("data-my-data-cleared=\"user_recent_search\"", html);
        Assert.Contains("Cleared 2 items.", html);
    }

    [Theory]
    [InlineData("users")]
    [InlineData("no_such_store")]
    [InlineData("request_log")]
    public async Task A_store_that_one_click_may_not_clear_changes_nothing_and_shows_the_error(string key)
    {
        using var f = NewFactory();
        var me = await UserSession.SignedInAsync(f, Id("Google", "my-data-keep-" + key));

        var res = await me.PostFormAsync("/account/privacy", "/account/privacy/clear/" + key);

        Assert.Equal("/account/privacy?error=1", res.Headers.Location!.OriginalString);
        Assert.Contains("data-my-data-error", await Body(await me.GetAsync("/account/privacy?error=1")));
        Assert.Equal(1, await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM users WHERE id = @id", new { id = me.UserId }));
    }

    [Fact]
    public async Task Refresh_history_is_cleared_except_the_last_hour_the_limit_still_reads()
    {
        using var f = NewFactory();
        var me = await UserSession.SignedInAsync(f, Id("Google", "my-data-refresh"));
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO refresh_log (resource_key, user_id, requested_utc, outcome) VALUES ('player:governor:1', @u, UTC_TIMESTAMP(6) - INTERVAL 3 HOUR, 'ok'), ('player:governor:2', @u, UTC_TIMESTAMP(6), 'ok')",
            new { u = me.UserId }
        );

        var res = await me.PostFormAsync("/account/privacy", "/account/privacy/clear/refresh_log");

        Assert.Equal("/account/privacy?cleared=refresh_log&n=1", res.Headers.Location!.OriginalString);
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM refresh_log WHERE user_id = @u", new { u = me.UserId }));
    }

    [Fact]
    public async Task The_page_renders_in_arabic_right_to_left()
    {
        using var f = NewFactory();
        var me = await UserSession.SignedInAsync(f, Id("Google", "my-data-ar"));
        me.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");

        var html = await Body(await me.GetAsync("/account/privacy"));

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("ما نحتفظ به عنك", html);
    }
}
