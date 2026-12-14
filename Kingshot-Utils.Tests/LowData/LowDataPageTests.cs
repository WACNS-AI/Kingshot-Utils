using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.LowData;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.LowData;

/// <summary>Low-data mode on real pages: the attributes on &lt;html&gt;, the scripts and font preloads that go, the form that sets it, and the Appearance card.</summary>
public sealed class LowDataPageTests
{
    private const string Arabic = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private static async Task<(HttpResponseMessage Res, string Html)> GetAsync(
        SiteFactory f,
        string url,
        string? saveData = null,
        string? lowDataCookie = null,
        string? cookies = null
    )
    {
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (saveData is not null)
            req.Headers.Add("Save-Data", saveData);
        var jar = string.Join("; ", new[] { lowDataCookie is null ? null : $"{LowDataCookie.Name}={lowDataCookie}", cookies }.Where(c => c is not null));
        if (jar.Length > 0)
            req.Headers.Add("Cookie", jar);
        var res = await client.SendAsync(req);
        return (res, await res.Content.ReadAsStringAsync());
    }

    private static string HtmlTag(string html) => Regex.Match(html, "<html [^>]*>").Value;

    private static async Task SetAsync(SiteFactory f, string key, string json)
    {
        var settings = f.Services.GetRequiredService<ISettings>();
        Assert.True((await settings.SetAsync(key, json, "test")).Ok, key);
    }

    [Fact]
    public async Task The_save_data_header_puts_the_attributes_on_html_and_drops_fonts_and_motion_scripts()
    {
        using var f = new SiteFactory();
        var (res, html) = await GetAsync(f, "/privacy", saveData: "on");
        var tag = HtmlTag(html);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-lowdata=\"on\"", tag);
        Assert.Contains("data-lowdata-fonts", tag);
        Assert.Contains("data-lowdata-motion", tag);
        Assert.Contains("data-aurora=\"still\"", tag);
        Assert.Contains("data-lowdata-poll=\"3\"", tag);
        Assert.Contains("data-lowdata-pause-hidden", tag);
        Assert.DoesNotContain("as=\"font\"", html);
        Assert.DoesNotContain("/js/k/aurora.js", html);
        Assert.DoesNotContain("/js/k/transitions.js", html);
        Assert.Contains("@view-transition{navigation:none}", html);
        // The aurora stays (still, not hidden).
        Assert.Contains("class=\"k-aurora\"", html);
        Assert.Contains("Save-Data", res.Headers.Vary);
    }

    [Fact]
    public async Task Without_the_header_nothing_changes_but_the_vary()
    {
        using var f = new SiteFactory();
        var (res, html) = await GetAsync(f, "/privacy");
        var tag = HtmlTag(html);

        Assert.DoesNotContain("data-lowdata", tag);
        Assert.DoesNotContain("data-aurora", tag);
        Assert.Contains("as=\"font\"", html);
        Assert.Contains("/js/k/aurora.js", html);
        Assert.Contains("/js/k/transitions.js", html);
        Assert.DoesNotContain("@view-transition", html);
        Assert.Contains("Save-Data", res.Headers.Vary);
    }

    [Fact]
    public async Task A_cookie_of_off_beats_the_header_and_a_cookie_of_on_works_without_it()
    {
        using var f = new SiteFactory();

        var (offRes, off) = await GetAsync(f, "/privacy", saveData: "on", lowDataCookie: "off");
        Assert.DoesNotContain("data-lowdata", HtmlTag(off));
        Assert.DoesNotContain("Save-Data", offRes.Headers.Vary);

        var (_, on) = await GetAsync(f, "/privacy", lowDataCookie: "on");
        Assert.Contains("data-lowdata=\"on\"", HtmlTag(on));
    }

    [Fact]
    public async Task Each_cut_switch_removes_only_its_own_attribute()
    {
        using var f = new SiteFactory();
        await SetAsync(f, LowDataSettings.CutFonts.Key, "false");
        await SetAsync(f, LowDataSettings.CutMotion.Key, "false");
        await SetAsync(f, LowDataSettings.PauseHiddenPolling.Key, "false");
        await SetAsync(f, LowDataSettings.PollMultiplier.Key, "5");

        var (_, html) = await GetAsync(f, "/privacy", saveData: "on");
        var tag = HtmlTag(html);

        Assert.Contains("data-lowdata=\"on\"", tag);
        Assert.DoesNotContain("data-lowdata-fonts", tag);
        Assert.DoesNotContain("data-lowdata-motion", tag);
        Assert.DoesNotContain("data-lowdata-pause-hidden", tag);
        Assert.DoesNotContain("data-aurora", tag);
        Assert.Contains("data-lowdata-poll=\"5\"", tag);
        Assert.Contains("as=\"font\"", html);
        Assert.Contains("/js/k/aurora.js", html);
        Assert.Contains("/js/k/transitions.js", html);
    }

    [Fact]
    public async Task The_master_switch_turns_the_mode_off_for_everyone()
    {
        using var f = new SiteFactory();
        await SetAsync(f, LowDataSettings.Enabled.Key, "false");

        var (_, html) = await GetAsync(f, "/privacy", saveData: "on", lowDataCookie: "on");

        Assert.DoesNotContain("data-lowdata", HtmlTag(html));
    }

    [Fact]
    public async Task Arabic_pages_keep_their_noto_preload_until_low_data_is_on()
    {
        using var f = new SiteFactory();

        var (_, normal) = await GetAsync(f, "/privacy", cookies: Arabic);
        var (_, low) = await GetAsync(f, "/privacy", saveData: "on", cookies: Arabic);

        Assert.Contains("NotoSansArabic", normal);
        Assert.DoesNotContain("NotoSansArabic", low.Split("</head>")[0]);
        Assert.Contains("dir=\"rtl\"", HtmlTag(low));
    }

    // POST /lowdata

    [Theory]
    [InlineData("on", "k_lowdata=on")]
    [InlineData("off", "k_lowdata=off")]
    public async Task Posting_a_mode_sets_the_cookie_and_goes_back_with_a_303(string mode, string expected)
    {
        using var f = new SiteFactory();
        var visitor = new UserSession(f);

        var res = await visitor.PostFormAsync("/appearance", "/lowdata", new() { ["mode"] = mode, ["returnUrl"] = "/appearance#lowdata" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/appearance#lowdata", res.Headers.Location?.OriginalString);
        var cookie = string.Join("\n", res.Headers.GetValues("Set-Cookie"));
        Assert.Contains(expected, cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Auto_removes_the_cookie()
    {
        using var f = new SiteFactory();
        var visitor = new UserSession(f);

        var res = await visitor.PostFormAsync("/appearance", "/lowdata", new() { ["mode"] = "auto" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Contains("k_lowdata=;", string.Join("\n", res.Headers.GetValues("Set-Cookie")));
    }

    [Fact]
    public async Task A_bad_mode_is_a_400_and_a_foreign_return_address_goes_home()
    {
        using var f = new SiteFactory();
        var visitor = new UserSession(f);

        var bad = await visitor.PostFormAsync("/appearance", "/lowdata", new() { ["mode"] = "maybe" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var foreign = await visitor.PostFormAsync("/appearance", "/lowdata", new() { ["mode"] = "on", ["returnUrl"] = "https://evil.example/" });
        Assert.Equal(HttpStatusCode.SeeOther, foreign.StatusCode);
        Assert.Equal("/", foreign.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task A_post_without_the_antiforgery_token_is_refused()
    {
        using var f = new SiteFactory();
        var visitor = new UserSession(f);

        var res = await visitor.PostAsync("/lowdata", new() { ["mode"] = "on" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // The Appearance card

    [Fact]
    public async Task The_appearance_card_checks_the_current_choice_and_follows_the_switch()
    {
        using var f = new SiteFactory();

        var (_, auto) = await GetAsync(f, "/appearance", saveData: "on");
        Assert.Contains("id=\"lowdata\"", auto);
        Assert.Matches("value=\"auto\" checked", auto);
        Assert.Contains("data-lowdata-device", auto); // the device is asking
        Assert.Contains("data-lowdata-now=\"on\"", auto);
        Assert.Contains("action=\"/lowdata\"", auto);

        var (_, off) = await GetAsync(f, "/appearance", lowDataCookie: "off");
        Assert.Matches("value=\"off\" checked", off);
        Assert.DoesNotContain("data-lowdata-device", off);
        Assert.Contains("data-lowdata-now=\"off\"", off);

        await SetAsync(f, LowDataSettings.Enabled.Key, "false");
        var (_, gone) = await GetAsync(f, "/appearance");
        Assert.DoesNotContain("id=\"lowdata\"", gone);
    }

    [Fact]
    public async Task The_appearance_card_speaks_arabic()
    {
        using var f = new SiteFactory();

        var (_, html) = await GetAsync(f, "/appearance", cookies: Arabic);

        Assert.Contains("وضع توفير البيانات", html);
        Assert.DoesNotContain("Low-data mode", html);
    }
}
