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

        Assert.Contains("kc-hero", html);
        var ids = new[] { "acct-player", "acct-home", "acct-plan", "acct-logins", "acct-delete" }
            .Select(id => (Id: id, At: html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal)))
            .ToList();
        Assert.All(ids, x => Assert.True(x.At >= 0, $"{x.Id} missing"));
        Assert.True(ids.Single(x => x.Id == "acct-player").At < ids.Single(x => x.Id == "acct-home").At);
        Assert.True(ids.Single(x => x.Id == "acct-home").At < ids.Single(x => x.Id == "acct-logins").At);
        Assert.True(ids.Single(x => x.Id == "acct-logins").At < ids.Single(x => x.Id == "acct-delete").At);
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
        Assert.Contains("kc-confirm kc-confirm--danger", li);
        Assert.Contains("kc-btn--danger", li);
        var action = li.IndexOf("action=\"/account/unlink/Google\"", StringComparison.Ordinal);
        Assert.True(action > 0, "unlink form missing");
        Assert.True(li.LastIndexOf("<details class=\"kc-confirm", action, StringComparison.Ordinal) >= 0, "remove form is not inside a confirm");
        Assert.True(li.IndexOf("</details>", action, StringComparison.Ordinal) > action, "remove form is not inside a confirm");
    }

    [Fact]
    public async Task Last_login_has_no_remove_control()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var logins = Section(await PageAsync(s), "acct-logins");

        Assert.DoesNotContain("/account/unlink/", logins);
        Assert.DoesNotContain("kc-confirm", logins);
        Assert.Contains("cannot be removed", logins);
    }

    [Fact]
    public async Task Delete_is_closed_and_confirmed()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var danger = Section(await PageAsync(s), "acct-delete");

        Assert.Contains("kc7-danger", danger);
        Assert.Contains("kc-confirm kc-confirm--danger", danger);
        Assert.Contains("action=\"/account/delete\"", danger);
        Assert.Contains("kc-btn--danger", danger);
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
