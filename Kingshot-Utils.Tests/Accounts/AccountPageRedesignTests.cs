using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

public class AccountPageRedesignTests
{
    private const string Gid = "183828662"; // player_full.json

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static SiteFactory NewLinkableFactory()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        return TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
    }

    /// <summary>The text from <c>&lt;section id="…"</c> up to its closing tag.</summary>
    private static string Section(string html, string id)
    {
        var start = html.IndexOf($"<section id=\"{id}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"section {id} missing");
        return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
    }

    /// <summary>The whole opening tag that contains <paramref name="marker"/>.</summary>
    private static string TagWith(string html, string marker)
    {
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{marker} missing");
        return html[html.LastIndexOf('<', at)..(html.IndexOf('>', at) + 1)];
    }

    private static async Task<string> PageAsync(UserSession s) => await (await s.GetAsync("/account")).Content.ReadAsStringAsync();

    [Fact]
    public async Task Page_is_a_hero_then_panels()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1", "a@example.com", true, "Ada Lovelace"));
        var html = await PageAsync(s);

        Assert.Contains("k-card--hero", html);
        var main = html[html.IndexOf("<main", StringComparison.Ordinal)..html.IndexOf("</main>", StringComparison.Ordinal)];
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", main);
        Assert.DoesNotContain("kc7-", main);
        var ids = new[] { "acct-player", "acct-home", "acct-plan", "acct-theme", "acct-logins", "acct-delete" }
            .Select(id => (Id: id, At: html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal)))
            .ToList();
        Assert.All(ids, x => Assert.True(x.At >= 0, $"{x.Id} missing"));
        Assert.True(ids.Single(x => x.Id == "acct-player").At < ids.Single(x => x.Id == "acct-home").At);
        Assert.True(ids.Single(x => x.Id == "acct-home").At < ids.Single(x => x.Id == "acct-logins").At);
        Assert.True(ids.Single(x => x.Id == "acct-logins").At < ids.Single(x => x.Id == "acct-delete").At);
    }

    [Fact]
    public async Task Theme_section_posts_the_enabled_themes_to_the_theme_switch()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var theme = Section(await PageAsync(s), "acct-theme");

        Assert.Contains("action=\"/theme\"", theme);
        Assert.Contains("method=\"post\"", theme);
        Assert.Contains("name=\"__RequestVerificationToken\"", theme);
        Assert.Contains("name=\"returnUrl\" value=\"/account", theme);
        // Automatic first, the current choice (the site default here) ticked.
        var radios = System.Text.RegularExpressions.Regex.Matches(theme, "<input[^>]*type=\"radio\"[^>]*>").Select(m => m.Value).ToList();
        Assert.True(radios.Count >= 1, "no theme radios");
        Assert.Contains("value=\"auto\"", radios[0]);
        Assert.Single(radios, r => r.Contains("checked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Theme_section_offers_only_enabled_themes()
    {
        using var f = NewFactory();
        await f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>()
            .SaveAsync(new Kingshot_Utils.Settings.SiteSettings { EnabledThemes = ["night", "jade"], DefaultTheme = "night" });
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var theme = Section(await PageAsync(s), "acct-theme");

        Assert.Contains("value=\"auto\"", theme);
        Assert.Contains("value=\"night\"", theme);
        Assert.Contains("value=\"jade\"", theme);
        Assert.DoesNotContain("value=\"ember\"", theme);
        Assert.DoesNotContain("value=\"day\"", theme);
        var radios = System.Text.RegularExpressions.Regex.Matches(theme, "<input[^>]*type=\"radio\"[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(3, radios.Count);
        Assert.Contains("checked", radios.Single(r => r.Contains("value=\"night\"", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Remove_is_a_two_step_danger_confirm()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await s.ExternalAsync(Id("Discord", "d1"), link: s.UserId);
        await s.GetAsync("/signin/callback");

        var html = await PageAsync(s);

        var from = html.IndexOf("data-login=\"Google\"", StringComparison.Ordinal);
        var li = html[from..html.IndexOf("</li>", from, StringComparison.Ordinal)];
        Assert.Contains("k-confirm k-confirm--danger", li);
        Assert.Contains("k-danger", li);
        var action = li.IndexOf("action=\"/account/unlink/Google\"", StringComparison.Ordinal);
        Assert.True(action > 0, "unlink form missing");
        Assert.True(li.LastIndexOf("<details class=\"k-confirm", action, StringComparison.Ordinal) >= 0, "remove form is not inside a confirm");
        Assert.True(li.IndexOf("</details>", action, StringComparison.Ordinal) > action, "remove form is not inside a confirm");
    }

    [Fact]
    public async Task Last_login_has_no_remove_control()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var logins = Section(await PageAsync(s), "acct-logins");

        Assert.DoesNotContain("/account/unlink/", logins);
        Assert.DoesNotContain("k-confirm", logins);
        Assert.Contains("cannot be removed", logins);
    }

    [Fact]
    public async Task Delete_is_closed_and_confirmed()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var danger = Section(await PageAsync(s), "acct-delete");

        Assert.Contains("k-account-danger", danger);
        Assert.Contains("k-confirm k-confirm--danger", danger);
        Assert.Contains("action=\"/account/delete\"", danger);
        Assert.Contains("k-danger", danger);
        Assert.Contains("name=\"__RequestVerificationToken\"", danger);
        var details = TagWith(danger, "<details");
        Assert.DoesNotContain(" open", details);
    }

    [Fact]
    public async Task Claims_fold_hidden_without_claims()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        Assert.DoesNotContain("data-account-claims", await PageAsync(s));
    }

    [Fact]
    public async Task Claims_fold_open_with_an_open_claim()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await f.Services.GetRequiredService<GovernorClaimStore>().CreateAsync(Gid, s.UserId!.Value, null, null, Png, "image/png");

        var html = await PageAsync(s);

        Assert.Contains(" open", TagWith(html, "id=\"acct-claims\""));
    }

    [Fact]
    public async Task Claim_code_and_ids_are_ltr()
    {
        using var f = NewLinkableFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var link = await s.PostFormAsync("/account", "/account/player", new() { ["governorId"] = Gid });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, link.StatusCode);
        await f.Services.GetRequiredService<GovernorClaimStore>().CreateAsync(Gid, s.UserId!.Value, null, null, Png, "image/png");

        var html = await PageAsync(s);

        Assert.Contains("dir=\"ltr\"", TagWith(html, "data-claim-code"));
        Assert.Contains("dir=\"ltr\"", TagWith(html, $"href=\"/players/{Gid}\""));
    }

    [Fact]
    public async Task Arabic_page_renders()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await s.PostFormAsync("/account", "/language/set", new() { ["culture"] = "ar", ["returnUrl"] = "/account" });

        var html = await PageAsync(s);

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("منطقة الخطر", html);
    }
}
