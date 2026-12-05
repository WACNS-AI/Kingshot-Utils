using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>One factory for the whole class, so the 28-page theory does not boot the app 28 times.</summary>
public sealed class AdminShellFixture : IDisposable
{
    public SiteFactory Factory { get; } =
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));

    public void Dispose() => Factory.Dispose();
}

public class AdminShellTests : IClassFixture<AdminShellFixture>
{
    private const string ArabicCookie = "c%3Dar%7Cuic%3Dar";
    private static readonly Regex DetailsKcFold = new("<details class=\"k-fold\"");

    private readonly AdminShellFixture _fixture;

    public AdminShellTests(AdminShellFixture fixture) => _fixture = fixture;

    public static TheoryData<string> OwnerPages()
    {
        var data = new TheoryData<string>();
        foreach (var section in AdminNavigation.Categories.SelectMany(c => c.Sections))
            data.Add(section.Href);
        return data;
    }

    private static string Between(string html, string open, string close)
    {
        var start = html.IndexOf(open, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{open} is missing");
        var end = html.IndexOf(close, start, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{close} is missing after {open}");
        return html[start..(end + close.Length)];
    }

    private static string Rail(string html) => Between(html, "<nav class=\"admin-rail\"", "</nav>");

    private static string Header(string html) => Between(html, "<header class=\"admin-top\">", "</header>");

    [Theory]
    [MemberData(nameof(OwnerPages))]
    public async Task Every_owner_page_sits_in_the_shell(string href)
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var res = await owner.GetAsync(href);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
        // Pages already on the v2 owner shell (_AdminLayout) carry its k-adm frame; the rest still carry the old chrome.
        if (html.Contains("class=\"k-body k-adm\"", StringComparison.Ordinal))
        {
            Assert.Contains("class=\"k-adm-frame", html);
            Assert.Contains("<header class=\"k-adm-top\">", html);
            Assert.Contains("class=\"k-adm-side\"", html);
            Assert.Contains("class=\"k-adm-nav\"", html);
            Assert.Contains("<main id=\"main\" class=\"k-adm-main", html);
            Assert.Contains("data-admin-where", html);
            return;
        }

        Assert.Contains("class=\"admin-side\"", html);
        Assert.Contains("class=\"admin-rail\"", html);
        Assert.Contains("class=\"admin-sheet\"", html);
        Assert.Contains("<header class=\"admin-top\">", html);
        Assert.Contains("data-admin-title", html);
    }

    public static TheoryData<string> V2OwnerPages() =>
        new()
        {
            "/admin", "/admin/status", "/admin/settings", "/admin/controls", "/admin/password", "/admin/traffic",
            "/admin/blocking", "/admin/audit", "/admin/errors", "/admin/logs", "/admin/site-log",
        };

    [Theory]
    [MemberData(nameof(V2OwnerPages))]
    public async Task The_site_and_security_pages_sit_in_the_v2_shell(string href)
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var html = await (await owner.GetAsync(href)).Content.ReadAsStringAsync();

        Assert.Contains("class=\"k-body k-adm\"", html);
        Assert.Contains("class=\"k-adm-frame", html);
        Assert.Contains("<header class=\"k-adm-top\">", html);
        Assert.Contains("class=\"k-adm-nav\"", html);
        Assert.DoesNotContain("class=\"admin-rail\"", html);
    }

    [Fact]
    public async Task Current_category_expands_its_pages()
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        var rail = Rail(html);

        Assert.Contains("data-admin-cat=\"datasources\" aria-current=true", rail);
        Assert.Contains("href=\"/admin/usage\" aria-current=page", rail);
        // The members category shows only its own link (which points at its first page) in the rail, not its other pages.
        Assert.Single(Regex.Matches(rail, "href=\"/admin/users\""));
        Assert.DoesNotContain("href=\"/admin/claims\"", rail);
        Assert.DoesNotContain("href=\"/admin/plans\"", rail);
    }

    [Fact]
    public async Task Header_shows_the_page_status_when_given()
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        Assert.Contains("data-admin-status=", html);
    }

    [Fact]
    public async Task Arabic_shell_mirrors()
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);
        owner.SetCookie(".AspNetCore.Culture", ArabicCookie);

        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();

        Assert.Matches("<html[^>]*dir=\"rtl\"", html);
        foreach (var name in new[] { "نظرة عامة", "المجتمع", "رموز الهدايا", "الأعضاء والصلاحيات", "مصادر البيانات", "الموقع والأمان" })
            Assert.Contains(name, html);
    }

    [Fact]
    public async Task Sign_out_form_is_in_the_header()
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        var header = Header(html);

        Assert.Single(Regex.Matches(html, "action=\"/admin/logout\""));
        Assert.Single(Regex.Matches(header, "action=\"/admin/logout\""));
    }

    [Fact]
    public async Task Settings_folds_use_the_k_fold_markup()
    {
        var owner = await AdminSession.SignedInAsync(_fixture.Factory);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.True(DetailsKcFold.Matches(html).Count >= 5, "settings folds should carry k-fold");
        Assert.DoesNotMatch("<details[^>]*class=\"[^\"]*kc-fold", html);
    }

    [Fact]
    public async Task Settings_header_says_when_no_home_is_set()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.Contains("data-admin-status=\"warn\"", html);
        Assert.Contains("No home kingdom set", html);

        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 42, HomeAllianceTag = "ABC" });

        html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();

        Assert.Contains("data-admin-status=\"ok\"", html);
        Assert.Contains("#42 · ABC", html);
    }

    [Theory]
    [InlineData(true, "warn", "Cached-only: On")]
    [InlineData(false, "info", "Cached-only: Off")]
    public async Task Controls_header_follows_cached_only(bool enabled, string tone, string text)
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var posted = await owner.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = enabled ? "true" : "false" });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, posted.StatusCode);

        var html = await (await owner.GetAsync("/admin/controls")).Content.ReadAsStringAsync();

        Assert.Contains($"data-admin-status=\"{tone}\"", html);
        Assert.Contains(text, html);
    }

    [Theory]
    [InlineData("/admin/settings")]
    [InlineData("/admin/password")]
    public async Task Settings_and_password_have_a_sticky_action_bar(string url)
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var bar = Between(html, "<div class=\"k-adm-actionbar\">", "</div>");

        Assert.Contains("type=\"submit\"", bar);
    }

    [Fact]
    public async Task Login_keeps_its_hooks_inside_the_panel()
    {
        using var f = new SiteFactory();

        var html = await (await new AdminSession(f).GetAsync("/admin/login")).Content.ReadAsStringAsync();

        Assert.Contains("k-adm-signin", html);
        Assert.True(html.Contains("data-login-unconfigured") || html.Contains("name=\"password\""));
    }
}
