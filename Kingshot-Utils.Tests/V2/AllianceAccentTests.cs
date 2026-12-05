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

public class AllianceAccentTests
{
    private static readonly string[] Themes = ["night", "day", "ember", "jade", "contrast"];

    private static string ThemesCss =>
        File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "02-themes.css"));

    private static string Token(string themeId, string name)
    {
        // The theme's own block: from its selector to the first closing brace.
        var block = Regex
            .Match(ThemesCss, @"\[data-theme=""" + themeId + @"""\][^{}]*\{(?<b>[^}]*)\}", RegexOptions.Singleline)
            .Groups["b"]
            .Value;
        return Regex.Match(block, "--" + name + @":\s*(?<v>[^;]+);").Groups["v"].Value.Trim();
    }

    [Theory]
    [InlineData("night", ThemeId.Night)]
    [InlineData("day", ThemeId.Day)]
    [InlineData("ember", ThemeId.Ember)]
    [InlineData("jade", ThemeId.Jade)]
    [InlineData("contrast", ThemeId.Contrast)]
    public void Every_hue_meets_contrast_in_every_theme(string id, ThemeId theme)
    {
        var bg = Token(id, "k-bg");
        var surface = Token(id, "k-surface");
        Assert.NotEmpty(bg);
        for (var hue = 0; hue < 360; hue++)
        {
            var (accent, onAccent) = AccentColour.For(hue, theme);
            Assert.True(ContrastMath.Ratio(accent, bg) >= 4.5, $"{id} hue {hue}: accent on the page {ContrastMath.Ratio(accent, bg):F2}");
            Assert.True(
                ContrastMath.Ratio(accent, surface) >= 4.5,
                $"{id} hue {hue}: accent on a card {ContrastMath.Ratio(accent, surface):F2}"
            );
            Assert.True(
                ContrastMath.Ratio(onAccent, accent) >= 4.5,
                $"{id} hue {hue}: text on the accent {ContrastMath.Ratio(onAccent, accent):F2}"
            );
        }
    }

    [Theory]
    [InlineData("night", ThemeId.Night)]
    [InlineData("day", ThemeId.Day)]
    [InlineData("ember", ThemeId.Ember)]
    [InlineData("jade", ThemeId.Jade)]
    [InlineData("contrast", ThemeId.Contrast)]
    public void Css_lightness_and_chroma_match_the_code(string id, ThemeId theme)
    {
        var inv = CultureInfo.InvariantCulture;
        Assert.Equal(AccentColour.Lightness(theme).ToString(inv), Token(id, "k-alliance-l"));
        Assert.Equal(AccentColour.Chroma(theme).ToString(inv), Token(id, "k-alliance-c"));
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
        await using var site = await SeededSite.CreateAsync();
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
        await using var site = await SeededSite.CreateAsync();
        var store = Store(site);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SetAsync(1241, "NAM", hue, CancellationToken.None));
        Assert.Null(await store.GetHueAsync(1241, "NAM", CancellationToken.None));
    }

    [Fact]
    public async Task Owner_only()
    {
        await using var site = await SeededSite.CreateAsync();
        const string url = "/admin/alliances/1241/NAM/accent";

        Assert.Equal(HttpStatusCode.Redirect, (await site.Guest().GetAsync(url)).StatusCode);
        var member = await site.UserAsync();
        var asMember = await member.GetAsync(url);
        Assert.NotEqual(HttpStatusCode.OK, asMember.StatusCode);
        var memberPost = await member.PostFormAsync("/", url, new() { ["hue"] = "10" });
        Assert.NotEqual(HttpStatusCode.OK, memberPost.StatusCode);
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

    [Fact]
    public async Task Signed_in_member_gets_alliance_hue()
    {
        await using var site = await SeededSite.CreateAsync();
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
        Assert.Null(await HueOf(site, member.UserId)); // open, not approved
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null, ct));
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
