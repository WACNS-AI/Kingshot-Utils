using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The tests that need a site share one seeded site (<see cref="SeededSiteFixture"/>); <see cref="InitializeAsync"/> puts back
/// what they write (the accent rows, the two test governors with their claims and links) before each test, so order does not matter.
/// </summary>
public class AllianceAccentTests(SeededSiteFixture fixture) : IClassFixture<SeededSiteFixture>, IAsyncLifetime
{
    private SeededSite Site => fixture.Site;

    private static readonly string[] TestGovernorIds = ["700000001", "700000002"];

    public async Task InitializeAsync()
    {
        var db = Site.Factory.Services.GetRequiredService<IMySqlDb>();
        var ct = CancellationToken.None;
        foreach (var gid in TestGovernorIds)
        {
            await db.ExecuteAsync("DELETE FROM governor_claims WHERE governor_id = @gid", new { gid }, ct);
            await db.ExecuteAsync("DELETE FROM governor_links WHERE governor_id = @gid", new { gid }, ct);
            await db.ExecuteAsync("DELETE FROM search_players WHERE governor_id = @gid", new { gid = long.Parse(gid, CultureInfo.InvariantCulture) }, ct);
        }

        await db.ExecuteAsync("DELETE FROM alliance_accent", ct: ct);
        // Drops the cached hues: the store bumps its cache version on every save.
        await Store(Site).SetAsync(1241, "NAM", null, ct);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly string[] Themes = ["night", "day", "ember", "jade", "contrast"];

    private static string ThemesCss =>
        File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "02-themes.css"));

    private static string BlockOf(string themeId) =>
        themeId == "auto-light"
            ? Regex
                .Match(ThemesCss, @"@media \(prefers-color-scheme: light\)\s*\{\s*\[data-theme=""auto""\]\s*\{(?<b>[^}]*)\}", RegexOptions.Singleline)
                .Groups["b"]
                .Value
            : Regex.Match(ThemesCss, @"\[data-theme=""" + themeId + @"""\][^{}]*\{(?<b>[^}]*)\}", RegexOptions.Singleline).Groups["b"].Value;

    private static string Token(string themeId, string name) =>
        Regex.Match(BlockOf(themeId), "--" + name + @":\s*(?<v>[^;]+);").Groups["v"].Value.Trim();

    // The themes as the stylesheet names them; auto-light is Auto on a light device (Day's numbers on Day's grounds).
    public static TheoryData<string, ThemeId> AllThemes =>
        new()
        {
            { "night", ThemeId.Night },
            { "auto", ThemeId.Auto },
            { "day", ThemeId.Day },
            { "auto-light", ThemeId.Day },
            { "ember", ThemeId.Ember },
            { "jade", ThemeId.Jade },
            { "contrast", ThemeId.Contrast },
        };

    /// <summary>Enough room over 4.5:1 that a small difference in a browser's colour maths cannot break it.</summary>
    private const double Required = 4.6;

    /// <summary>
    /// The contract is the CSS Color 4 gamut-mapped colour (what browsers show for an oklch() outside sRGB); the plain
    /// channel-clipped colour is held to the same bar so a renderer that only clips is safe too.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllThemes))]
    public void Every_hue_meets_contrast_in_every_theme(string id, ThemeId theme)
    {
        var bg = Token(id, "k-bg");
        var surface = Token(id, "k-surface");
        var cssOnAccent = Token(id, "k-on-accent");
        Assert.NotEmpty(bg);
        foreach (var gamutMap in new[] { true, false })
        {
            var model = gamutMap ? "gamut-mapped" : "clipped";
            var worst = double.MaxValue;
            for (var hue = 0; hue < 360; hue++)
            {
                var (accent, onAccent) = AccentColour.For(hue, theme);
                // Text on the accent uses the theme's own --k-on-accent, which the code must agree with.
                Assert.Equal(1d, ContrastMath.Ratio(cssOnAccent, onAccent), 3);
                var page = ContrastMath.Ratio(accent, bg, gamutMap: gamutMap);
                var card = ContrastMath.Ratio(accent, surface, gamutMap: gamutMap);
                var text = ContrastMath.Ratio(cssOnAccent, accent, gamutMap: gamutMap);
                worst = Math.Min(worst, Math.Min(page, Math.Min(card, text)));
                Assert.True(page >= Required, $"{id} {model} hue {hue}: accent on the page {page:F2}");
                Assert.True(card >= Required, $"{id} {model} hue {hue}: accent on a card {card:F2}");
                Assert.True(text >= Required, $"{id} {model} hue {hue}: text on the accent {text:F2}");
            }

            Assert.True(worst >= Required, $"{id} {model}: worst {worst:F2}");
        }
    }

    [Theory]
    [MemberData(nameof(AllThemes))]
    public void Css_alliance_tokens_match_the_code(string id, ThemeId theme)
    {
        var inv = CultureInfo.InvariantCulture;
        Assert.Equal(AccentColour.Lightness(theme).ToString(inv), Token(id, "k-alliance-l"));
        Assert.Equal(AccentColour.Chroma(theme).ToString(inv), Token(id, "k-alliance-c"));
    }

    [Fact]
    public void Css_accent_formula_builds_the_code_colour()
    {
        var rule = Regex.Match(ThemesCss, @"\[style\*=""--k-alliance-hue""\]\s*\{(?<b>[^}]*)\}", RegexOptions.Singleline).Groups["b"].Value;
        var formula = Regex.Match(rule, @"--k-accent:\s*(?<v>[^;]+);").Groups["v"].Value.Trim();
        var inv = CultureInfo.InvariantCulture;
        foreach (var (id, theme) in new[] { ("night", ThemeId.Night), ("day", ThemeId.Day), ("ember", ThemeId.Ember), ("jade", ThemeId.Jade), ("contrast", ThemeId.Contrast) })
        {
            var built = formula
                .Replace("var(--k-alliance-l)", Token(id, "k-alliance-l"), StringComparison.Ordinal)
                .Replace("var(--k-alliance-c)", Token(id, "k-alliance-c"), StringComparison.Ordinal)
                .Replace("var(--k-alliance-hue)", 137.ToString(inv), StringComparison.Ordinal);
            Assert.Equal(AccentColour.For(137, theme).Accent, built);
        }
    }

    [Fact]
    public void Gamut_mapping_matches_clipping_inside_sRGB_and_differs_outside()
    {
        Assert.Equal(ContrastMath.Ratio("oklch(0.6 0.05 200)", "#000", gamutMap: true), ContrastMath.Ratio("oklch(0.6 0.05 200)", "#000"), 6);
        Assert.NotEqual(ContrastMath.Ratio("oklch(0.7 0.3 145)", "#000", gamutMap: true), ContrastMath.Ratio("oklch(0.7 0.3 145)", "#000"));
    }

    [Fact]
    public void Accent_is_an_oklch_string_for_the_hue()
    {
        var (accent, onAccent) = AccentColour.For(210, ThemeId.Night);
        Assert.Equal("oklch(0.78 0.14 210)", accent);
        Assert.StartsWith("oklch(", onAccent);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(360)]
    public void Accent_colour_refuses_a_hue_out_of_range(int hue) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AccentColour.For(hue, ThemeId.Night));

    private static AllianceAccentStore Store(SeededSite site) => site.Factory.Services.GetRequiredService<AllianceAccentStore>();

    [Fact]
    public async Task Store_round_trips_and_clears()
    {
        var site = Site;
        var store = Store(site);
        var ct = CancellationToken.None;

        Assert.Null(await store.GetHueAsync(1241, "NAM", ct));
        await store.SetAsync(1241, "NAM", 200, ct);
        Assert.Equal(200, await store.GetHueAsync(1241, "NAM", ct));
        await store.SetAsync(1241, "NAM", 0, ct);
        Assert.Equal(0, await store.GetHueAsync(1241, "NAM", ct));
        Assert.Null(await store.GetHueAsync(1241, "nam", ct)); // tags are case-sensitive, as in the search index
        await store.SetAsync(1241, "NAM", null, ct);
        Assert.Null(await store.GetHueAsync(1241, "NAM", ct));
        await store.SetAsync(1241, "NAM", null, ct); // clearing nothing is fine
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(360)]
    [InlineData(5000)]
    public async Task Hue_out_of_range_is_refused(int hue)
    {
        var site = Site;
        var store = Store(site);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SetAsync(1241, "NAM", hue, CancellationToken.None));
        Assert.Null(await store.GetHueAsync(1241, "NAM", CancellationToken.None));
    }

    [Fact]
    public async Task Owner_only()
    {
        var site = Site;
        const string url = "/admin/alliances/1241/NAM/accent";
        await EnsureAllianceAsync(site, 1241, "NAM");
        HttpStatusCode[] refused = [HttpStatusCode.Redirect, HttpStatusCode.Forbidden];

        Assert.Equal(HttpStatusCode.Redirect, (await site.Guest().GetAsync(url)).StatusCode);
        var member = await site.UserAsync();
        Assert.Contains((await member.GetAsync(url)).StatusCode, refused);
        Assert.Contains((await member.PostFormAsync("/", url, new() { ["hue"] = "10" })).StatusCode, refused);
        Assert.Null(await Store(site).GetHueAsync(1241, "NAM", CancellationToken.None));

        var owner = await site.OwnerAsync();
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url)).StatusCode);
        var saved = await owner.PostFormAsync(url, url, new() { ["hue"] = "120" });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(120, await Store(site).GetHueAsync(1241, "NAM", CancellationToken.None));

        var bad = await owner.PostFormAsync(url, url, new() { ["hue"] = "360" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Equal(120, await Store(site).GetHueAsync(1241, "NAM", CancellationToken.None));

        var cleared = await owner.PostFormAsync(url, url, new() { ["hue"] = "" });
        Assert.Equal(HttpStatusCode.Redirect, cleared.StatusCode);
        Assert.Null(await Store(site).GetHueAsync(1241, "NAM", CancellationToken.None));
    }

    private static Task EnsureAllianceAsync(SeededSite site, int kid, string tag) =>
        site.Factory.Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO search_alliances (kid, tag, name, updated_utc) VALUES (@kid, @tag, 'Test alliance', UTC_TIMESTAMP(6)) ON DUPLICATE KEY UPDATE updated_utc = VALUES(updated_utc)",
                new { kid, tag },
                CancellationToken.None
            );

    [Fact]
    public async Task Unknown_alliance_is_not_found_and_cannot_be_coloured()
    {
        var site = Site;
        var owner = await site.OwnerAsync();
        const string url = "/admin/alliances/999999/ZZZZ/accent";

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(url)).StatusCode);
        var post = await owner.PostFormAsync("/admin/history", url, new() { ["hue"] = "10" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Null(await Store(site).GetHueAsync(999999, "ZZZZ", CancellationToken.None));
    }

    [Fact]
    public async Task Member_hue_is_cached_for_the_setting_and_a_change_shows_at_once()
    {
        var site = Site;
        var (member, store) = await ApprovedMemberAsync(site, 300);
        var db = site.Factory.Services.GetRequiredService<IMySqlDb>();

        Assert.Equal(300, await HueOf(site, member.UserId));
        // Behind the store's back: the cached answer stands for the cache time ...
        await db.ExecuteAsync("UPDATE alliance_accent SET hue = 10 WHERE kingdom_id = 1241 AND tag = 'NAM'", ct: CancellationToken.None);
        Assert.Equal(300, await HueOf(site, member.UserId));
        // ... but a change through the store is seen on the next request.
        await store.SetAsync(1241, "NAM", 45, CancellationToken.None);
        Assert.Equal(45, await HueOf(site, member.UserId));
    }

    [Fact]
    public async Task Member_lookup_reads_every_table_through_an_index()
    {
        var site = Site;
        var db = site.Factory.Services.GetRequiredService<IMySqlDb>();
        await ApprovedMemberAsync(site, 300);

        var plan = await db.QueryAsync<ExplainRow>("EXPLAIN " + AllianceAccentStore.MemberHueSql, new { id = 1L }, readOnly: true, ct: CancellationToken.None);

        Assert.NotEmpty(plan);
        foreach (var row in plan)
            Assert.True(row.Key is { Length: > 0 } && !string.Equals(row.Type, "ALL", StringComparison.OrdinalIgnoreCase), $"{row.Table}: type {row.Type}, key {row.Key}");
    }

    private sealed class ExplainRow
    {
        public string Table { get; set; } = "";
        public string? Type { get; set; }
        public string? Key { get; set; }
    }

    /// <summary>A signed-in member holding a governor, through an approved claim, in alliance 1241/NAM coloured <paramref name="hue"/>.</summary>
    private static async Task<(UserSession Member, AllianceAccentStore Store)> ApprovedMemberAsync(SeededSite site, int hue)
    {
        var db = site.Factory.Services.GetRequiredService<IMySqlDb>();
        var claims = site.Factory.Services.GetRequiredService<GovernorClaimStore>();
        var store = Store(site);
        var ct = CancellationToken.None;
        const long gid = 700000002;
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];
        await db.ExecuteAsync(
            "INSERT INTO search_players (governor_id, nick_name, kid, alliance_tag, updated_utc) VALUES (@gid, 'Accent Tester', 1241, 'NAM', UTC_TIMESTAMP(6))",
            new { gid },
            ct
        );
        await store.SetAsync(1241, "NAM", hue, ct);
        var member = await site.UserAsync();
        var claim = await claims.CreateAsync(gid.ToString(CultureInfo.InvariantCulture), member.UserId!.Value, null, null, png, "image/png", ct);
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null, ct));
        return (member, store);
    }

    [Fact]
    public async Task Signed_in_member_gets_alliance_hue()
    {
        var site = Site;
        var db = site.Factory.Services.GetRequiredService<IMySqlDb>();
        var claims = site.Factory.Services.GetRequiredService<GovernorClaimStore>();
        var store = Store(site);
        var ct = CancellationToken.None;
        const string gid = "700000001";
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

        await db.ExecuteAsync(
            "INSERT INTO search_players (governor_id, nick_name, kid, alliance_tag, updated_utc) VALUES (@gid, 'Accent Tester', 1241, 'NAM', UTC_TIMESTAMP(6))",
            new { gid = long.Parse(gid, CultureInfo.InvariantCulture) },
            ct
        );
        await store.SetAsync(1241, "NAM", 300, ct);

        var member = await site.UserAsync();
        Assert.Null(await HueOf(site, member.UserId)); // no claim yet

        var claim = await claims.CreateAsync(gid, member.UserId!.Value, null, null, png, "image/png", ct);
        await store.SetAsync(1241, "NAM", 300, ct); // any change through the store drops the cached answers
        Assert.Null(await HueOf(site, member.UserId)); // open, not approved
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null, ct));
        await store.SetAsync(1241, "NAM", 300, ct);
        Assert.Equal(300, await HueOf(site, member.UserId));
        Assert.Null(await HueOf(site, null)); // signed out

        await store.SetAsync(1241, "NAM", null, ct);
        Assert.Null(await HueOf(site, member.UserId)); // alliance without a colour
    }

    private static async Task<int?> HueOf(SeededSite site, long? userId)
    {
        using var scope = site.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AllianceAccentStore>().GetHueForMemberAsync(userId, CancellationToken.None);
    }
}
