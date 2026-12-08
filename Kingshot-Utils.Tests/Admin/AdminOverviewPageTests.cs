using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminOverviewPageTests
{
    private static readonly string[] Ids = ["claims", "codes", "keys", "accounts", "redeem", "proxies", "errors", "crawler", "database"];

    private static readonly Regex TileId = new("data-overview-item=\"([a-z]+)\"");

    private static SiteFactory FactoryWith(FakeMightPulseClient fake, FakeApiKeyStore? keys = null) =>
        new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClient>(fake);
            if (keys is not null)
                s.AddSingleton<IApiKeyStore>(keys);
        });

    /// <summary>With the Needs you queue on (the default, S8-c) the claims and codes tiles move into its card; these tests cover the tiles, so they switch it off.</summary>
    private static Task QueueOffAsync(SiteFactory f) => f.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.enabled", "false", null);

    /// <summary>The markup of one tile, from its opening attribute to the end of its list item.</summary>
    private static string Tile(string html, string id)
    {
        var marker = html.IndexOf($"data-overview-item=\"{id}\"", StringComparison.Ordinal);
        Assert.True(marker >= 0, $"tile {id} is missing");
        var start = html.LastIndexOf("<li>", marker, StringComparison.Ordinal);
        return html[start..html.IndexOf("</li>", marker, StringComparison.Ordinal)];
    }

    /// <summary>The markup of one tile group, from its opening attribute to the end of its list.</summary>
    private static string Group(string html, string name)
    {
        var start = html.IndexOf($"data-overview=\"{name}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"group {name} is missing");
        return html[start..html.IndexOf("</ul>", start, StringComparison.Ordinal)];
    }

    private static async Task SeedOpenClaimAsync(IMySqlDb db)
    {
        await db.ExecuteAsync(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Claimant', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync(
            """
            INSERT INTO governor_claims (governor_id, claimant_user_id, code, screenshot_type, status, created_utc)
            VALUES ('100', (SELECT MIN(id) FROM users), 'ABC123', 'image/png', 'open', UTC_TIMESTAMP(6))
            """
        );
    }

    private static async Task SeedPendingCodesAsync(IMySqlDb db, int count)
    {
        for (var i = 0; i < count; i++)
            await db.ExecuteAsync(
                "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES (@code, 'pending', UTC_TIMESTAMP(6), 'owner')",
                new { code = $"PEND{i}" }
            );
    }

    [Fact]
    public async Task With_the_queue_on_the_claims_and_codes_tiles_give_way_to_its_card()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        var ids = TileId.Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(Ids.Except(["claims", "codes"]).Order(), ids.Order());
    }

    [Fact]
    public async Task Overview_lists_nine_tiles()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await QueueOffAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var ids = TileId.Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(9, ids.Count);
        Assert.Equal(Ids.Order(), ids.Order());
    }

    [Fact]
    public async Task Pending_claim_and_code_show_up_as_attention()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedOpenClaimAsync(db);
        await SeedPendingCodesAsync(db, 2);
        await QueueOffAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        var attention = Group(html, "attention");
        Assert.Contains("data-overview-item=\"claims\"", attention);
        Assert.Contains("data-overview-item=\"codes\"", attention);

        var claims = Tile(html, "claims");
        Assert.Contains("data-level=\"Warn\"", claims);
        Assert.Contains("class=\"k-adm-tile-count k-num\" dir=\"ltr\">1</span>", claims);
        Assert.Contains("href=\"/admin/claims\"", claims);

        var codes = Tile(html, "codes");
        Assert.Contains("class=\"k-adm-tile-count k-num\" dir=\"ltr\">2</span>", codes);
        Assert.Contains("href=\"/admin/gift-codes\"", codes);
    }

    [Fact]
    public async Task Nothing_waiting_says_so()
    {
        using var f = FactoryWith(new FakeMightPulseClient(), new FakeApiKeyStore().Add(1));
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        Assert.Contains("data-overview-empty", html);
        Assert.DoesNotContain("data-overview=\"attention\"", html);
    }

    [Fact]
    public async Task Error_window_follows_the_setting()
    {
        using var f = FactoryWith(new FakeMightPulseClient(), new FakeApiKeyStore().Add(1));
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var at = TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-30);
        await db.ExecuteAsync(
            "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) VALUES (@at, @trace, 'test', 'Test', 'm', '')",
            new { at, trace = new string('0', 32) }
        );
        var owner = await AdminSession.SignedInAsync(f);

        var before = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();
        Assert.Contains("data-overview-item=\"errors\"", Group(before, "clear"));

        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { OverviewWindowHours = 48 });

        var after = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();
        Assert.Contains("data-overview-item=\"errors\"", Group(after, "attention"));
    }

    [Fact]
    public async Task Arabic_page_translates_the_tiles()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await QueueOffAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        // The header is one of the two Arabic states, depending on what the test database already holds.
        Assert.True(html.Contains("يحتاج انتباهك", StringComparison.Ordinal) || html.Contains("كل شيء سليم", StringComparison.Ordinal));
        Assert.Contains("طلبات ملكية المعرّف", html);
        Assert.Contains("الزاحف", html);
    }

    [Fact]
    public async Task Overview_makes_no_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake, new FakeApiKeyStore().Add(1));
        var owner = await AdminSession.SignedInAsync(f);

        await owner.GetAsync("/admin");

        Assert.Equal(0, fake.Usage.Calls);
    }
}
