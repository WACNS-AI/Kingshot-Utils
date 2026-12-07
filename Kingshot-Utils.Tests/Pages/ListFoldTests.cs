using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Pages;

/// <summary>
/// Secondary lists on the admin pages are folds: closed above "fold lists longer than N rows" (a site setting), open at or
/// below it or when something in them needs attention, and each keeps its id so anchor links still land.
/// </summary>
public class ListFoldTests
{
    private const string Png = "image/png";

    private static SiteFactory NewSite() =>
        TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()))
        );

    private static async Task SetFoldAsync(IServiceProvider services, int rows)
    {
        var settings = services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { ListFoldRows = rows });
    }

    private static async Task<string> PageAsync(AdminSession owner, string url)
    {
        var res = await owner.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>The opening tag of the <c>details</c> carrying <paramref name="marker"/>.</summary>
    private static string Fold(string html, string marker)
    {
        var m = Regex.Match(html, "<details[^>]*" + Regex.Escape(marker) + "[^>]*>");
        // A page may mark a wrapper element just above the fold instead (the v2 K/_Fold partial renders the details itself).
        if (!m.Success)
            m = Regex.Match(html, Regex.Escape(marker) + @"[^>]*>\s*(<details[^>]*>)");
        Assert.True(m.Success, $"no fold marked {marker}");
        return m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value : m.Value;
    }

    private static void AssertClosed(string html, string marker, string? id = null)
    {
        var tag = Fold(html, marker);
        Assert.DoesNotContain(" open", tag);
        if (id is not null)
            Assert.Contains($"id=\"{id}\"", tag);
    }

    private static void AssertOpen(string html, string marker, string? id = null)
    {
        var tag = Fold(html, marker);
        Assert.Contains("open=\"open\"", tag);
        if (id is not null)
            Assert.Contains($"id=\"{id}\"", tag);
    }

    // ------------------------------------------------------------------ the setting --

    [Fact]
    public void The_default_is_ten_rows_and_the_range_is_1_to_200()
    {
        Assert.Equal(10, new SiteSettings().ListFoldRows);
        Assert.Equal(1, SiteSettings.MinListFoldRows);
        Assert.Equal(200, SiteSettings.MaxListFoldRows);
    }

    [Theory]
    [InlineData(10, 10, false, true)] // at the limit: open
    [InlineData(11, 10, false, false)] // one over: closed
    [InlineData(11, 10, true, true)] // attention opens it whatever its length
    [InlineData(0, 1, false, true)]
    public void A_list_is_open_up_to_the_limit_or_when_it_needs_attention(int rows, int limit, bool attention, bool expected) =>
        Assert.Equal(expected, Kingshot_Utils.Localization.ListFolds.IsOpen(rows, limit, attention));

    [Fact]
    public async Task Admin_settings_has_the_field_and_saves_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await PageAsync(owner, "/admin/settings");
        var tag = Regex.Match(html, "<input[^>]*name=\"ListFoldRows\"[^>]*>").Value;
        Assert.Contains("min=\"1\"", tag);
        Assert.Contains("max=\"200\"", tag);
        Assert.Contains("value=\"10\"", tag);

        var form = RenderedForm.One(html, "/admin/settings");
        await form.SubmitAsync(owner, "/admin/settings", RenderedForm.Changes(("ListFoldRows", "25")));
        Assert.Equal(25, (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).ListFoldRows);

        var bad = await form.SubmitAsync(owner, "/admin/settings", RenderedForm.Changes(("ListFoldRows", "0")));
        Assert.Contains("data-admin-error=\"ListFoldRowsRange\"", await bad.Content.ReadAsStringAsync());
        Assert.Equal(25, (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).ListFoldRows);
    }

    // ------------------------------------------------------------------ blocking --

    [Fact]
    public async Task Banned_accounts_fold_closed_above_the_limit_and_open_below_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var name in new[] { "Banned One", "Banned Two" })
            await db.ExecuteAsync(
                "INSERT INTO users (display_name, security_stamp, banned_utc, created_utc) VALUES (@name, 'stamp', UTC_TIMESTAMP(), UTC_TIMESTAMP())",
                new { name }
            );

        await SetFoldAsync(f.Services, 1);
        var closed = await PageAsync(owner, "/admin/blocking");
        AssertClosed(closed, "id=\"blocking-accounts\"", "blocking-accounts");
        Assert.Contains("data-banned-user=", closed); // the rows are still there, one click away

        await SetFoldAsync(f.Services, 2);
        AssertOpen(await PageAsync(owner, "/admin/blocking"), "id=\"blocking-accounts\"", "blocking-accounts");
    }

    // ------------------------------------------------------------------ claims --

    [Fact]
    public async Task Decided_claims_fold_closed_above_the_limit_and_open_below_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var claimant = (await UserSession.SignedInAsync(f, Accounts.SignInFlowTests.Id("Google", "folder", name: "Fold Claimant")))
            .UserId!
            .Value;
        var claims = f.Services.GetRequiredService<GovernorClaimStore>();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];
        for (var i = 0; i < 2; i++)
        {
            var claim = await claims.CreateAsync("18382866" + i, claimant, null, null, png, Png);
            await claims.RejectAsync(claim.Id, "no");
        }

        await SetFoldAsync(f.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/claims"), "data-decided-fold", "claims-decided");

        await SetFoldAsync(f.Services, 2);
        AssertOpen(await PageAsync(owner, "/admin/claims"), "data-decided-fold", "claims-decided");
    }

    // ------------------------------------------------------------------ removals --

    [Fact]
    public async Task Removed_players_fold_closed_above_the_limit_and_open_below_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        foreach (var gid in new[] { "134423818", "134423819" })
        {
            var id = (await removals.RequestAsync(gid, null, "please", null, CancellationToken.None)).RequestId;
            Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        }

        await SetFoldAsync(f.Services, 1);
        var closed = await PageAsync(owner, "/admin/removals");
        AssertClosed(closed, "data-removed-fold", "removals-removed");
        Assert.Contains("data-removed=\"134423818\"", closed);

        await SetFoldAsync(f.Services, 2);
        AssertOpen(await PageAsync(owner, "/admin/removals"), "data-removed-fold", "removals-removed");
    }

    // ------------------------------------------------------------------ data reset --

    [Fact]
    public async Task The_kept_tables_fold_closed_above_the_limit_and_open_below_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);

        await SetFoldAsync(f.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/data/reset"), "id=\"reset-kept-title\"", "reset-kept-title");

        await SetFoldAsync(f.Services, SiteSettings.MaxListFoldRows);
        AssertOpen(await PageAsync(owner, "/admin/data/reset"), "id=\"reset-kept-title\"", "reset-kept-title");
    }

    // ------------------------------------------------------------------ gift codes --

    [Fact]
    public async Task Gift_code_sources_inactive_codes_and_runs_fold_by_the_limit()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        var owner = await AdminSession.SignedInAsync(env.Site);
        foreach (var code in new[] { "OLD00001", "OLD00002" })
        {
            await env.Codes.AddByOwnerAsync(code, null);
            Assert.True(await env.Codes.EndAsync((await env.Codes.FindAsync(code))!.Id));
        }
        for (var i = 0; i < 2; i++)
            Assert.Equal(
                HttpStatusCode.Redirect,
                (await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/run", new())).StatusCode
            );

        await SetFoldAsync(env.Site.Services, 1);
        var closed = await PageAsync(owner, "/admin/gift-codes");
        AssertClosed(closed, "id=\"sources\"", "sources");
        AssertClosed(closed, "id=\"inactive-title\"", "inactive-title");
        AssertClosed(closed, "id=\"runs-list\"", "runs-list");
        Assert.Contains("id=\"runs\"", closed); // the anchor the check-now redirect uses is still there
        Assert.Contains("data-inactive-code=\"OLD00001\"", closed);

        // After a check the run list opens by itself, so the new run is in view.
        AssertOpen(await PageAsync(owner, "/admin/gift-codes?done=checked"), "id=\"runs-list\"", "runs-list");

        await SetFoldAsync(env.Site.Services, 20);
        var open = await PageAsync(owner, "/admin/gift-codes");
        AssertOpen(open, "id=\"sources\"", "sources");
        AssertOpen(open, "id=\"inactive-title\"", "inactive-title");
        AssertOpen(open, "id=\"runs-list\"", "runs-list");
    }

    // ------------------------------------------------------------------ lists with something below them --

    [Fact]
    public async Task Lists_with_a_form_below_them_fold_by_the_limit()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var ips = f.Services.GetRequiredService<Kingshot_Utils.Features.Access.IpBlockList>();
        await ips.AddAsync("203.0.113.0/24", null, null, null, null);
        await ips.AddAsync("198.51.100.0/24", null, null, null, null);
        await owner.PostFormAsync("/admin/api-accounts", "/admin/api-accounts/add", new() { ["name"] = "Second account" });

        await SetFoldAsync(f.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/blocking"), "id=\"blocks-fold\"", "blocks-fold");
        AssertClosed(await PageAsync(owner, "/admin/api-accounts"), "id=\"accounts-fold\"", "accounts-fold");
        var access = await PageAsync(owner, "/admin/access");
        Assert.Matches("data-feature-group=\"[^\"]+\"[^>]*>\\s*<details[^>]*id=\"access-group-", access);
        Assert.DoesNotMatch("<details[^>]*id=\"access-group-[^\"]+\"[^>]*open=", access);

        await SetFoldAsync(f.Services, SiteSettings.MaxListFoldRows);
        AssertOpen(await PageAsync(owner, "/admin/blocking"), "id=\"blocks-fold\"", "blocks-fold");
        AssertOpen(await PageAsync(owner, "/admin/api-accounts"), "id=\"accounts-fold\"", "accounts-fold");
        Assert.Matches("<details[^>]*id=\"access-group-[^\"]+\"[^>]*open=", await PageAsync(owner, "/admin/access"));
    }

    [Fact]
    public async Task Active_gift_codes_fold_past_the_limit_and_open_after_an_approval()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        await env.Codes.AddByOwnerAsync("LIVE0001", null);
        await env.Codes.AddByOwnerAsync("LIVE0002", null);

        await SetFoldAsync(env.Site.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/gift-codes"), "id=\"codes-fold\"", "codes-fold");
        AssertOpen(await PageAsync(owner, "/admin/gift-codes?done=approved-all"), "id=\"codes-fold\"", "codes-fold");

        await SetFoldAsync(env.Site.Services, 2);
        AssertOpen(await PageAsync(owner, "/admin/gift-codes"), "id=\"codes-fold\"", "codes-fold");
    }

    // ------------------------------------------------------------------ gift redeem --

    [Fact]
    public async Task Redeem_progress_and_registered_ids_fold_by_the_same_limit()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        await env.PublishAsync("VIP888");
        foreach (var gid in new[] { "123456789", "123456788" })
        {
            env.KnowPlayer(gid);
            await env.Players.RegisterSelfAsync(gid);
        }
        var owner = await AdminSession.SignedInAsync(env.Site);

        await SetFoldAsync(env.Site.Services, 1);
        var closed = await PageAsync(owner, "/admin/gift-redeem");
        AssertClosed(closed, "id=\"progress-title\"", "progress-title");
        AssertClosed(closed, "id=\"players-list\"");
        Assert.Contains("data-progress=\"VIP777\"", closed);

        await SetFoldAsync(env.Site.Services, 10);
        var open = await PageAsync(owner, "/admin/gift-redeem");
        AssertOpen(open, "id=\"progress-title\"", "progress-title");
        AssertOpen(open, "id=\"players-list\"");

        // A filter opens the players fold whatever its length.
        await SetFoldAsync(env.Site.Services, 1);
        AssertOpen(await PageAsync(owner, "/admin/gift-redeem?pq=1234"), "id=\"players-list\"");
    }

    // ------------------------------------------------------------------ bear hunt import --

    [Fact]
    public async Task The_import_preview_folds_unless_a_row_is_skipped()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/bear-hunt/{hunt.Id}/import";
        await SetFoldAsync(env.Site.Services, 1);

        var clean = await (
            await owner.PostFormAsync(url, url, new() { ["text"] = "Name\tDamage\nAnn\t1.5B\nBo\t300M" })
        ).Content.ReadAsStringAsync();
        AssertClosed(clean, "data-preview-fold", "preview-title");
        Assert.Contains("data-import-row=\"2\"", clean);

        var skipped = await (
            await owner.PostFormAsync(url, url, new() { ["text"] = "Name\tDamage\nAnn\t1.5B\nBo\t300M\nCy\tlots" })
        ).Content.ReadAsStringAsync();
        AssertOpen(skipped, "data-preview-fold", "preview-title");
    }

    // ------------------------------------------------------------------ "opens early" conditions --

    [Fact]
    public async Task Keys_fold_opens_for_an_unhealthy_key_and_after_an_action()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyStore>();
        var pool = f.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyPool>();
        var one = await store.AddAsync("one", "kss_abcdef1234567890WXYZ");
        await store.AddAsync("two", "kss_abcdef1234567890ABCD");
        await pool.ReloadAsync();
        await SetFoldAsync(f.Services, 1);

        AssertClosed(await PageAsync(owner, "/admin/keys"), "id=\"keys-fold\"", "keys-fold");
        AssertOpen(await PageAsync(owner, "/admin/keys?done=added"), "id=\"keys-fold\"", "keys-fold");

        pool.LeaseOf(one)!.Governor.Block(TimeSpan.FromSeconds(30));
        AssertOpen(await PageAsync(owner, "/admin/keys"), "id=\"keys-fold\"", "keys-fold");
    }

    [Fact]
    public async Task Accounts_and_events_folds_open_on_an_error()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        await env.EventAsync();
        await env.EventAsync(inHours: 72);
        await owner.PostFormAsync("/admin/api-accounts", "/admin/api-accounts/add", new() { ["name"] = "Second account" });
        await SetFoldAsync(env.Site.Services, 1);

        AssertClosed(await PageAsync(owner, "/admin/events"), "id=\"events-fold\"", "events-fold");
        AssertOpen(await PageAsync(owner, "/admin/events?error=type"), "id=\"events-fold\"", "events-fold");
        AssertClosed(await PageAsync(owner, "/admin/api-accounts"), "id=\"accounts-fold\"", "accounts-fold");
        var failed = await owner.PostFormAsync("/admin/api-accounts", "/admin/api-accounts/add", new() { ["name"] = "Second account" });
        AssertOpen(await failed.Content.ReadAsStringAsync(), "id=\"accounts-fold\"", "accounts-fold");
    }

    [Fact]
    public async Task Signups_fold_opens_for_an_unverified_signup_and_after_an_attendance_click()
    {
        using var env = new EventsEnv();
        await env.Home();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var ev = await env.EventAsync();
        var type = await env.TypeAsync();
        foreach (var gid in new[] { "123456789", "123456788" })
        {
            env.KnowPlayer(gid);
            await env.Signups.SubmitAsync(
                ev,
                type,
                new Kingshot_Utils.Features.Events.SignupInput(gid, null, null, null, null, null),
                null
            );
        }
        await SetFoldAsync(env.Site.Services, 1);
        var url = $"/admin/events/{ev.Id}";

        AssertClosed(await PageAsync(owner, url), "id=\"signups-fold\"", "signups-fold");
        AssertOpen(await PageAsync(owner, url + "?done=attendance"), "id=\"signups-fold\"", "signups-fold");

        env.MightPulse.Player.Returns(Kingshot_Utils.MightPulse.MightPulseStatus.Unavailable);
        await env.Signups.SubmitAsync(
            ev,
            type,
            new Kingshot_Utils.Features.Events.SignupInput("123456787", null, null, null, null, null),
            null
        );
        AssertOpen(await PageAsync(owner, url), "id=\"signups-fold\"", "signups-fold");
    }

    [Fact]
    public async Task Sources_fold_opens_for_a_failing_source_and_after_a_source_action()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        await SetFoldAsync(env.Site.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/gift-codes"), "id=\"sources\"", "sources");
        AssertOpen(await PageAsync(owner, "/admin/gift-codes?done=source-changed"), "id=\"sources\"", "sources");

        var source = (await env.Sources.AllAsync())[0];
        await env.Sources.RecordAsync(source.Id, Kingshot_Utils.Features.GiftCodes.SourceState.Failed, null, "boom");
        AssertOpen(await PageAsync(owner, "/admin/gift-codes"), "id=\"sources\"", "sources");
    }

    [Fact]
    public async Task Active_codes_fold_opens_after_an_expiry_recheck()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        await env.Codes.AddByOwnerAsync("LIVE0001", null);
        await env.Codes.AddByOwnerAsync("LIVE0002", null);
        await SetFoldAsync(env.Site.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/gift-codes"), "id=\"codes-fold\"", "codes-fold");
        AssertOpen(await PageAsync(owner, "/admin/gift-codes?done=expiry-recheck"), "id=\"codes-fold\"", "codes-fold");
    }

    [Fact]
    public async Task Progress_fold_opens_when_a_code_has_paused_rows()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        await env.PublishAsync("VIP888");
        env.KnowPlayer("123456789");
        await env.Players.RegisterSelfAsync("123456789");
        var owner = await AdminSession.SignedInAsync(env.Site);
        await SetFoldAsync(env.Site.Services, 1);
        AssertClosed(await PageAsync(owner, "/admin/gift-redeem"), "id=\"progress-title\"", "progress-title");

        await env.Players.SetPausedAsync("123456789", true);
        AssertOpen(await PageAsync(owner, "/admin/gift-redeem"), "id=\"progress-title\"", "progress-title");
    }

    [Fact]
    public async Task An_access_group_opens_for_an_orphaned_audience()
    {
        using var f = NewSite();
        var plans = f.Services.GetRequiredService<Kingshot_Utils.Features.Plans.PlanService>();
        await plans.SaveAsync(new Kingshot_Utils.Features.Plans.Plan(0, "gone", "Gone", null, 5, 100, 5, false, true));
        var owner = await AdminSession.SignedInAsync(f);
        await SetFoldAsync(f.Services, 1);
        await RenderedForm
            .With(await PageAsync(owner, "/admin/access"), "/admin/access/save")
            .Single(x => x.ValueOf("featureKey") == "kvk.matchups")
            .SubmitAsync(owner, "/admin/access", new Dictionary<string, string?> { ["level"] = "owner", ["alsoPlan"] = "gone" });
        Assert.True(await plans.DeleteAsync((await plans.ListAsync()).Single(p => p.Key == "gone").Id));

        var html = await PageAsync(owner, "/admin/access");
        Assert.Matches("<details[^>]*id=\"access-group-kvk\"[^>]*open=", html); // the orphan's group
        Assert.DoesNotMatch("<details[^>]*id=\"access-group-giftcodes\"[^>]*open=", html); // another group stays closed
    }
}
