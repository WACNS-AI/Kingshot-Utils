using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Tests.Admin;

public class AttentionRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime NowUtc = Now.UtcDateTime;

    private static ApiKeyHealth Key(
        int id = 1,
        string group = "default",
        bool enabled = true,
        bool invalid = false,
        bool breaker = false,
        DateTimeOffset? blockedUntil = null,
        RateLimitSnapshot? latest = null
    ) => new(id, $"key{id}", "1234", enabled, invalid, breaker, blockedUntil, latest, group);

    private static ApiKeyHealth Usable(int id = 1, string group = "default") => Key(id, group);

    private static ApiKeyHealth Broken(int id = 1, string group = "default") => Key(id, group, breaker: true);

    private static ExitStatus Exit(bool proxy, DateTime? coolingUntil = null) => new("label", proxy, coolingUntil, null, null, 0, 0, 0);

    // ------------------------------------------------------------ usable keys --

    [Fact]
    public void Usable_key_is_usable()
    {
        Assert.True(AttentionRules.IsUsable(Usable(), Now));
    }

    [Fact]
    public void Disabled_invalid_or_breaker_open_key_is_not_usable()
    {
        Assert.False(AttentionRules.IsUsable(Key(enabled: false), Now));
        Assert.False(AttentionRules.IsUsable(Key(invalid: true), Now));
        Assert.False(AttentionRules.IsUsable(Key(breaker: true), Now));
    }

    [Fact]
    public void Key_with_zero_remaining_day_is_not_usable()
    {
        var key = Key(latest: new RateLimitSnapshot(null, null, null, 5000, 0, null));

        Assert.False(AttentionRules.IsUsable(key, Now));
    }

    [Fact]
    public void Key_with_zero_remaining_day_is_usable_after_reset()
    {
        var key = Key(latest: new RateLimitSnapshot(null, null, null, 5000, 0, Now));

        Assert.False(AttentionRules.IsUsable(key, Now.AddSeconds(-1)));
        Assert.True(AttentionRules.IsUsable(key, Now));
    }

    [Fact]
    public void Key_with_unknown_remaining_day_is_usable()
    {
        var key = Key(latest: new RateLimitSnapshot(null, null, null, null, null, null));

        Assert.True(AttentionRules.IsUsable(key, Now));
    }

    [Fact]
    public void Key_blocked_until_the_future_is_not_usable()
    {
        Assert.False(AttentionRules.IsUsable(Key(blockedUntil: Now.AddMinutes(5)), Now));
    }

    [Fact]
    public void Key_blocked_until_the_past_is_usable()
    {
        Assert.True(AttentionRules.IsUsable(Key(blockedUntil: Now.AddMinutes(-5)), Now));
    }

    // -------------------------------------------------------------------- keys --

    [Fact]
    public void Keys_with_none_stored_is_warn()
    {
        var item = AttentionRules.Keys([], Now);

        Assert.Equal("keys", item.Id);
        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Keys.None", item.SummaryKey);
        Assert.Equal("/admin/keys", item.Href);
    }

    [Fact]
    public void Keys_with_none_usable_is_bad()
    {
        var item = AttentionRules.Keys([Broken(1), Broken(2)], Now);

        Assert.Equal(AttentionLevel.Bad, item.Level);
        Assert.Equal("Admin.Overview.Keys.NoneUsable", item.SummaryKey);
        Assert.Equal(["2"], item.SummaryArgs);
    }

    [Fact]
    public void Keys_some_usable_is_warn_with_both_counts()
    {
        var item = AttentionRules.Keys([Usable(1), Broken(2), Usable(3)], Now);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Keys.Some", item.SummaryKey);
        Assert.Equal(["2", "3"], item.SummaryArgs);
    }

    [Fact]
    public void Keys_all_usable_is_ok()
    {
        var item = AttentionRules.Keys([Usable(1), Usable(2)], Now);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Keys.All", item.SummaryKey);
        Assert.Equal(["2"], item.SummaryArgs);
    }

    // ---------------------------------------------------------------- accounts --

    [Fact]
    public void Accounts_with_no_keys_is_off()
    {
        var item = AttentionRules.Accounts([], Now);

        Assert.Equal(AttentionLevel.Off, item.Level);
        Assert.Equal("Admin.Overview.Accounts.None", item.SummaryKey);
        Assert.Equal("/admin/api-accounts", item.Href);
    }

    [Fact]
    public void Accounts_group_by_account_group()
    {
        var item = AttentionRules.Accounts([Broken(1, "a"), Broken(2, "a"), Usable(3, "b")], Now);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Accounts.SomeDown", item.SummaryKey);
        Assert.Equal(["1", "2"], item.SummaryArgs);
    }

    [Fact]
    public void Accounts_group_names_compare_ignoring_case()
    {
        var item = AttentionRules.Accounts([Usable(1, "Main"), Usable(2, "main")], Now);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Accounts.AllUp", item.SummaryKey);
        Assert.Equal(["1"], item.SummaryArgs);
    }

    [Fact]
    public void Accounts_all_groups_down_is_bad()
    {
        var item = AttentionRules.Accounts([Broken(1, "a"), Broken(2, "b")], Now);

        Assert.Equal(AttentionLevel.Bad, item.Level);
        Assert.Equal("Admin.Overview.Accounts.AllDown", item.SummaryKey);
        Assert.Equal(["2"], item.SummaryArgs);
    }

    // ------------------------------------------------------------------ claims --

    [Fact]
    public void Claims_none_open_is_ok()
    {
        var item = AttentionRules.Claims(0);

        Assert.Equal("claims", item.Id);
        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Claims.None", item.SummaryKey);
        Assert.Equal("/admin/claims", item.Href);
    }

    [Fact]
    public void Claims_waiting_is_warn_with_count()
    {
        var item = AttentionRules.Claims(4);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Claims.Waiting", item.SummaryKey);
        Assert.Equal(["4"], item.SummaryArgs);
        Assert.Equal(4, item.Count);
    }

    // ------------------------------------------------------------------- codes --

    [Fact]
    public void Codes_none_pending_is_ok()
    {
        var item = AttentionRules.Codes(0);

        Assert.Equal("codes", item.Id);
        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Codes.None", item.SummaryKey);
        Assert.Equal("/admin/gift-codes", item.Href);
    }

    [Fact]
    public void Codes_waiting_is_warn()
    {
        var item = AttentionRules.Codes(2);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Codes.Waiting", item.SummaryKey);
        Assert.Equal(["2"], item.SummaryArgs);
        Assert.Equal(2, item.Count);
    }

    // ------------------------------------------------------------------ redeem --

    [Fact]
    public void Redeem_off_is_off_even_when_paused()
    {
        var paused = new RedeemState(GiftRedeemService.PauseCaptcha, null, null);

        var item = AttentionRules.Redeem(false, paused, NowUtc);

        Assert.Equal("redeem", item.Id);
        Assert.Equal(AttentionLevel.Off, item.Level);
        Assert.Equal("Admin.Overview.Redeem.Off", item.SummaryKey);
        Assert.Equal("/admin/gift-redeem", item.Href);
    }

    [Fact]
    public void Redeem_running_is_ok()
    {
        var item = AttentionRules.Redeem(true, new RedeemState(null, null, null), NowUtc);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Redeem.Running", item.SummaryKey);
    }

    [Fact]
    public void Redeem_paused_by_owner_is_warn_and_other_reasons_are_bad()
    {
        var owner = AttentionRules.Redeem(true, new RedeemState(GiftRedeemService.PauseOwner, null, null), NowUtc);
        var captcha = AttentionRules.Redeem(true, new RedeemState(GiftRedeemService.PauseCaptcha, null, null), NowUtc);
        var exits = AttentionRules.Redeem(true, new RedeemState(GiftRedeemService.PauseExits, NowUtc.AddMinutes(5), null), NowUtc);

        Assert.Equal(AttentionLevel.Warn, owner.Level);
        Assert.Equal(AttentionLevel.Bad, captcha.Level);
        Assert.Equal(AttentionLevel.Bad, exits.Level);
        Assert.Equal("Admin.Overview.Redeem.Paused", captcha.SummaryKey);
        Assert.Equal([GiftRedeemService.PauseCaptcha], captcha.SummaryArgs);
    }

    [Fact]
    public void Redeem_pause_that_has_ended_is_running()
    {
        var expired = new RedeemState(GiftRedeemService.PauseExits, NowUtc.AddMinutes(-1), null);

        Assert.Equal(AttentionLevel.Ok, AttentionRules.Redeem(true, expired, NowUtc).Level);
    }

    // ----------------------------------------------------------------- proxies --

    [Fact]
    public void Proxies_redeem_off_is_off()
    {
        var item = AttentionRules.Proxies(false, [Exit(true)], NowUtc);

        Assert.Equal("proxies", item.Id);
        Assert.Equal(AttentionLevel.Off, item.Level);
        Assert.Equal("Admin.Overview.Proxies.Off", item.SummaryKey);
        Assert.Equal("/admin/gift-redeem#redeem-exits", item.Href);
    }

    [Fact]
    public void Proxies_direct_only_is_off()
    {
        var item = AttentionRules.Proxies(true, [Exit(false)], NowUtc);

        Assert.Equal(AttentionLevel.Off, item.Level);
        Assert.Equal("Admin.Overview.Proxies.DirectOnly", item.SummaryKey);
    }

    [Fact]
    public void Proxies_none_cooling_is_ok()
    {
        var item = AttentionRules.Proxies(true, [Exit(true), Exit(true, NowUtc.AddMinutes(-1))], NowUtc);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Proxies.Ready", item.SummaryKey);
        Assert.Equal(["2", "2"], item.SummaryArgs);
    }

    [Fact]
    public void Proxies_all_cooling_is_bad()
    {
        var item = AttentionRules.Proxies(true, [Exit(true, NowUtc.AddMinutes(1)), Exit(true, NowUtc.AddMinutes(2))], NowUtc);

        Assert.Equal(AttentionLevel.Bad, item.Level);
        Assert.Equal("Admin.Overview.Proxies.AllCooling", item.SummaryKey);
    }

    [Fact]
    public void Proxies_some_cooling_is_warn_with_both_counts()
    {
        var item = AttentionRules.Proxies(true, [Exit(true, NowUtc.AddMinutes(1)), Exit(true)], NowUtc);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Proxies.Some", item.SummaryKey);
        Assert.Equal(["1", "2"], item.SummaryArgs);
    }

    // ------------------------------------------------------------------ errors --

    [Fact]
    public void Errors_none_is_ok_with_the_window()
    {
        var item = AttentionRules.Errors(0, false, 24);

        Assert.Equal("errors", item.Id);
        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Errors.None", item.SummaryKey);
        Assert.Equal(["24"], item.SummaryArgs);
        Assert.Equal("/admin/errors", item.Href);
    }

    [Fact]
    public void Errors_some_is_warn_with_grouped_count()
    {
        var item = AttentionRules.Errors(1234, false, 48);

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Errors.Some", item.SummaryKey);
        Assert.Equal(["1,234", "48"], item.SummaryArgs);
        Assert.Equal(1234, item.Count);
    }

    [Fact]
    public void Errors_capped_shows_plus()
    {
        var item = AttentionRules.Errors(1000, true, 24);

        Assert.Equal(["1,000+", "24"], item.SummaryArgs);
        Assert.Equal(1000, item.Count);
    }

    // ----------------------------------------------------------------- crawler --

    [Fact]
    public void Crawler_disabled_is_off()
    {
        var item = AttentionRules.Crawler(false, null, null);

        Assert.Equal("crawler", item.Id);
        Assert.Equal(AttentionLevel.Off, item.Level);
        Assert.Equal("Admin.Overview.Crawler.Off", item.SummaryKey);
        Assert.Equal("/admin/crawler", item.Href);
    }

    [Fact]
    public void Crawler_error_never_leaks_its_text()
    {
        var item = AttentionRules.Crawler(true, Now, "https://x/?key=secret");

        Assert.Equal(AttentionLevel.Warn, item.Level);
        Assert.Equal("Admin.Overview.Crawler.Error", item.SummaryKey);
        Assert.DoesNotContain(item.SummaryArgs, a => a.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public void Crawler_blank_error_is_not_an_error()
    {
        Assert.Equal(AttentionLevel.Ok, AttentionRules.Crawler(true, Now, "   ").Level);
    }

    [Fact]
    public void Crawler_enabled_without_a_tick_is_waiting()
    {
        var item = AttentionRules.Crawler(true, null, null);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Crawler.Waiting", item.SummaryKey);
    }

    [Fact]
    public void Crawler_enabled_with_a_tick_is_running()
    {
        var item = AttentionRules.Crawler(true, Now, null);

        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Crawler.Running", item.SummaryKey);
    }

    // ---------------------------------------------------------------- database --

    [Fact]
    public void Database_reachable_is_ok()
    {
        var item = AttentionRules.Database(true);

        Assert.Equal("database", item.Id);
        Assert.Equal(AttentionLevel.Ok, item.Level);
        Assert.Equal("Admin.Overview.Database.Ok", item.SummaryKey);
        Assert.Equal("/admin/status", item.Href);
    }

    [Fact]
    public void Database_down_is_bad()
    {
        var item = AttentionRules.Database(false);

        Assert.Equal(AttentionLevel.Bad, item.Level);
        Assert.Equal("Admin.Overview.Database.Down", item.SummaryKey);
    }

    // ---------------------------------------------------------------- unknown --

    [Fact]
    public void Unknown_is_not_an_attention_item()
    {
        var item = AttentionRules.Unknown("claims", "/admin/claims");

        Assert.Equal("claims", item.Id);
        Assert.Equal(AttentionLevel.Unknown, item.Level);
        Assert.Equal("Admin.Overview.Unknown", item.SummaryKey);
        Assert.Empty(item.SummaryArgs);
        Assert.Equal("/admin/claims", item.Href);
        Assert.False(item.NeedsAttention);
    }

    // ------------------------------------------------------- attention grouping --

    [Fact]
    public void NeedsAttention_is_true_only_for_bad_and_warn()
    {
        Assert.True(new AttentionItem("x", AttentionLevel.Bad, "k", [], "/").NeedsAttention);
        Assert.True(new AttentionItem("x", AttentionLevel.Warn, "k", [], "/").NeedsAttention);
        Assert.False(new AttentionItem("x", AttentionLevel.Ok, "k", [], "/").NeedsAttention);
        Assert.False(new AttentionItem("x", AttentionLevel.Off, "k", [], "/").NeedsAttention);
        Assert.False(new AttentionItem("x", AttentionLevel.Unknown, "k", [], "/").NeedsAttention);
    }

    [Fact]
    public void Overview_attention_lists_bad_before_warn_and_clear_lists_the_rest()
    {
        var warn = new AttentionItem("w", AttentionLevel.Warn, "k", [], "/");
        var bad = new AttentionItem("b", AttentionLevel.Bad, "k", [], "/");
        var ok = new AttentionItem("o", AttentionLevel.Ok, "k", [], "/");
        var unknown = new AttentionItem("u", AttentionLevel.Unknown, "k", [], "/");
        var overview = new AdminOverview([warn, ok, bad, unknown]);

        Assert.Equal(["b", "w"], overview.Attention.Select(i => i.Id));
        Assert.Equal(["o", "u"], overview.Clear.Select(i => i.Id));
    }
}
