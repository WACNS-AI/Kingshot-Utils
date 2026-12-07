using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The Notifications page on a real site: the gate, the inbox, marking read, and the settings form. Runs on a throwaway test database.</summary>
public sealed class NotificationsPageTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static IMySqlDb Db(SiteFactory f) => f.Services.GetRequiredService<IMySqlDb>();

    private static async Task<UserSession> SignInAsync(SiteFactory f, string key = "n1") => await UserSession.SignedInAsync(f, Id("Google", key, name: "Notify " + key));

    /// <summary>One sent in-app entry for the user, <paramref name="ago"/> old.</summary>
    private static async Task<long> SeedAsync(SiteFactory f, long userId, string type, string key, TimeSpan ago, bool read = false, string? url = "/gift-codes")
    {
        var created = DateTime.UtcNow - ago;
        var messageId = await Db(f)
            .ExecuteScalarAsync<long>(
                """
                INSERT INTO notification_message (type_key, dedupe_key, scope, args, url, expires_utc, state, created_utc)
                VALUES (@type, @key, 'user', '{"code":"ABC123"}', @url, @expires, 'fanned', @created); SELECT LAST_INSERT_ID();
                """,
                new { type, key, url, expires = created.AddDays(2), created }
            );
        return await Db(f)
            .ExecuteScalarAsync<long>(
                """
                INSERT INTO notification_delivery (message_id, channel, user_id, status, priority, deliver_after_utc, sent_utc, read_utc, created_utc)
                VALUES (@messageId, 'inapp', @userId, 'sent', 5, @created, @created, @readUtc, @created); SELECT LAST_INSERT_ID();
                """,
                new { messageId, userId, created, readUtc = read ? created : (DateTime?)null }
            );
    }

    [Fact]
    public async Task A_guest_is_sent_to_sign_in_for_the_page_and_its_posts()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var guest = new UserSession(f);
        foreach (var url in new[] { "/notifications", "/notifications/settings" })
        {
            var res = await guest.GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
            Assert.StartsWith("/signin", new Uri(new Uri("http://localhost"), res.Headers.Location!).PathAndQuery, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_empty_inbox_says_so_and_points_to_the_settings()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var html = await (await s.GetAsync("/notifications")).Content.ReadAsStringAsync();
        Assert.Contains("data-notify-empty", html);
        Assert.Contains("No alerts yet.", html);
        Assert.Contains("href=\"/notifications/settings\"", html);
    }

    [Fact]
    public async Task The_inbox_lists_the_newest_first_with_text_an_unread_mark_and_the_count_in_the_menu()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var older = await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:1", TimeSpan.FromHours(3), read: true);
        var newer = await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:2", TimeSpan.FromMinutes(5));
        var html = await (await s.GetAsync("/notifications")).Content.ReadAsStringAsync();

        Assert.Contains("New gift code", html);
        Assert.True(html.IndexOf($"data-notify-item=\"{newer}\"", StringComparison.Ordinal) < html.IndexOf($"data-notify-item=\"{older}\"", StringComparison.Ordinal));
        Assert.Contains($"data-notify-item=\"{newer}\" data-unread=\"true\"", html);
        Assert.Contains($"data-notify-item=\"{older}\" data-unread=\"false\"", html);
        Assert.Contains("1 unread", html);
        Assert.Contains("5 min ago", html);
        Assert.Contains("data-notify-unread", html); // the badge in the account menu
    }

    [Fact]
    public async Task Opening_a_row_marks_it_read_and_goes_to_its_page_and_never_touches_another_users_row()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var other = await SignInAsync(f, "n2");
        var mine = await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:1", TimeSpan.FromMinutes(5), url: "/gift-codes");
        var theirs = await SeedAsync(f, other.UserId!.Value, NotifyTypes.GiftCodeNew, "code:2", TimeSpan.FromMinutes(5));

        var res = await s.PostFormAsync("/notifications", "/notifications/read", new() { ["id"] = mine.ToString(), ["go"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/gift-codes", res.Headers.Location?.ToString());
        Assert.NotNull(await Db(f).ExecuteScalarAsync<DateTime?>("SELECT read_utc FROM notification_delivery WHERE id = @mine", new { mine }));

        await s.PostFormAsync("/notifications", "/notifications/read", new() { ["id"] = theirs.ToString(), ["go"] = "true" });
        Assert.Null(await Db(f).ExecuteScalarAsync<DateTime?>("SELECT read_utc FROM notification_delivery WHERE id = @theirs", new { theirs }));
    }

    [Fact]
    public async Task Mark_all_read_clears_the_unread_mark_of_every_entry_of_the_user()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:1", TimeSpan.FromMinutes(5));
        await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:2", TimeSpan.FromMinutes(6));
        await s.PostFormAsync("/notifications", "/notifications/read", new() { ["all"] = "true" });
        Assert.Equal(0, await Db(f).ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_delivery WHERE user_id = @id AND read_utc IS NULL", new { id = s.UserId }));
    }

    [Fact]
    public async Task The_inbox_pages_by_keyset_with_the_page_size_the_owner_set()
    {
        using var f = NewFactory();
        Assert.True((await f.Services.GetRequiredService<ISettings>().SetAsync("notify.inbox.page_size", "5", "test")).Ok);
        var s = await SignInAsync(f);
        for (var i = 0; i < 7; i++)
            await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:" + i, TimeSpan.FromMinutes(10 + i));
        var html = await (await s.GetAsync("/notifications")).Content.ReadAsStringAsync();
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(html, "data-notify-item=").Count);
        Assert.Contains("data-pager=\"keyset\"", html);
    }

    [Fact]
    public async Task The_settings_tab_shows_the_in_app_column_for_the_types_the_reader_may_use_and_no_push_column_yet()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var html = await (await s.GetAsync("/notifications/settings")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"pref.gift.code.new.inapp\"", html);
        Assert.DoesNotContain(".push\"", html);
        Assert.Contains("name=\"quietStart\"", html);
        Assert.Contains("name=\"hideDetails\"", html);
        Assert.Contains("name=\"scope\"", html);
    }

    [Fact]
    public async Task Saving_keeps_the_table_sparse_and_writes_quiet_hours_and_privacy()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var id = s.UserId!.Value;

        // gift.code.new is on in-app by default: leaving the switch out turns it off (one row); posting it on again removes the row.
        var off = await s.PostFormAsync(
            "/notifications/settings",
            "/notifications/settings",
            new() { ["quietEnabled"] = "true", ["quietStart"] = "22:30", ["quietEnd"] = "06:15", ["hideDetails"] = "true", ["scope"] = "kingdom" }
        );
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        var rows = await Db(f).QueryAsync<(string TypeKey, string Channel, bool Enabled)>("SELECT type_key, channel, enabled FROM notification_pref WHERE user_id = @id", new { id });
        Assert.Contains(rows, r => r.TypeKey == NotifyTypes.GiftCodeNew && r.Channel == "inapp" && !r.Enabled);
        var settings = await f.Services.GetRequiredService<InboxStore>().SettingsAsync(id, default);
        Assert.True(settings.QuietEnabled);
        Assert.Equal(22 * 60 + 30, settings.QuietStartMin);
        Assert.Equal(6 * 60 + 15, settings.QuietEndMin);
        Assert.True(settings.HideDetails);
        Assert.Equal("kingdom", settings.ScheduleScope);

        var on = await s.PostFormAsync("/notifications/settings", "/notifications/settings", new() { ["pref.gift.code.new.inapp"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        Assert.DoesNotContain(
            await Db(f).QueryAsync<(string TypeKey, string Channel, bool Enabled)>("SELECT type_key, channel, enabled FROM notification_pref WHERE user_id = @id AND type_key = 'gift.code.new'", new { id }),
            r => r.Channel == "inapp"
        );
    }

    [Fact]
    public async Task Quiet_hours_switched_on_without_both_times_show_the_error_and_save_nothing()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var res = await s.PostFormAsync("/notifications/settings", "/notifications/settings", new() { ["quietEnabled"] = "true", ["quietStart"] = "", ["quietEnd"] = "07:00" });
        var html = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("Pick a start and an end time.", html);
        Assert.Equal(0, await Db(f).ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_user_settings WHERE user_id = @id", new { id = s.UserId }));
    }

    [Fact]
    public async Task With_the_master_switch_off_the_page_says_so_and_the_past_inbox_still_shows()
    {
        using var f = NewFactory();
        Assert.True((await f.Services.GetRequiredService<ISettings>().SetAsync("notify.enabled", "false", "test")).Ok);
        var s = await SignInAsync(f);
        await SeedAsync(f, s.UserId!.Value, NotifyTypes.GiftCodeNew, "code:1", TimeSpan.FromMinutes(5));
        var html = await (await s.GetAsync("/notifications")).Content.ReadAsStringAsync();
        Assert.Contains("Alerts are switched off on this site for now.", html);
        Assert.Contains("data-notify-inbox", html);
    }

    [Fact]
    public async Task A_save_whose_settings_part_fails_leaves_the_switches_unsaved_too()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var id = s.UserId!.Value;
        var store = f.Services.GetRequiredService<InboxStore>();

        // An unknown scope is refused by the column, after the switch rows were written in the same transaction.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            store.SaveAsync(id, [(NotifyTypes.GiftCodeNew, "inapp", false, false)], new UserNotifySettings(false, null, null, false, "bogus"), 60, 120, DateTime.UtcNow, default)
        );

        Assert.Equal(0, await Db(f).ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_pref WHERE user_id = @id", new { id }));
    }
}
