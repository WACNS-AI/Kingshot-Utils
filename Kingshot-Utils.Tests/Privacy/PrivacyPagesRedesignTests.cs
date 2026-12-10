using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;
using static Kingshot_Utils.Tests.Privacy.PlayerRemovalsTests;

namespace Kingshot_Utils.Tests.Privacy;

public class PrivacyPagesRedesignTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    /// <summary>The text of one batch 7 string in the English resource file.</summary>
    private static string EnglishValue(string key)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var doc = XDocument.Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", "SharedResource.resx"));
        var value = doc.Root!.Elements("data").First(e => e.Attribute("name")?.Value == key).Element("value")?.Value;
        Assert.False(string.IsNullOrEmpty(value), $"no English value for {key}");
        return value!;
    }

    /// <summary>The markup between a marker and the closing tag that follows it.</summary>
    private static string Between(string html, string marker, string closing)
    {
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no {marker}");
        return html[start..html.IndexOf(closing, start, StringComparison.Ordinal)];
    }

    private static int Count(string text, string needle) => Regex.Matches(text, Regex.Escape(needle)).Count;

    [Fact]
    public async Task Privacy_lists_every_catalog_store_in_generated_groups_and_has_closed_folds()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/privacy"));

        Assert.Equal(5, Count(html, "data-privacy-group=\""));
        foreach (var store in Kingshot_Utils.Features.Privacy.PrivacyCatalog.All)
            Assert.Contains($"data-privacy-store=\"{store.Key}\"", html);
        Assert.Equal(3, Count(html, "class=\"k-fold\""));
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
        Assert.DoesNotMatch(new Regex("<details[^>]* open[\\s>]"), html);
    }

    [Fact]
    public async Task Privacy_links_to_delete()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/privacy"));

        Assert.Contains("href=\"/privacy/delete-data\"", html);
        Assert.Matches(new Regex("<a [^>]*k-btn k-btn--glass[^>]*href=\"/privacy/delete-data\"|<a [^>]*href=\"/privacy/delete-data\"[^>]*k-btn k-btn--glass"), html);
    }

    [Fact]
    public async Task DeleteData_has_steps_and_links()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/privacy/delete-data"));

        Assert.Equal(3, Count(Between(html, "data-delete-steps", "</ol>"), "<li"));
        Assert.Contains("data-delete-account-link", html);
        Assert.Contains("data-remove-player-link", html);
        Assert.Contains("href=\"/privacy/remove-player\"", html);
    }

    [Fact]
    public async Task DeleteData_link_text_follows_sign_in()
    {
        using var f = NewFactory();
        var signInText = EnglishValue("DeleteData.SignInLink");
        var accountText = EnglishValue("DeleteData.AccountLink");

        var anonymous = await Body(await new UserSession(f).GetAsync("/privacy/delete-data"));
        Assert.Contains(signInText, Between(anonymous, "data-delete-account-link", "</a>"));
        Assert.DoesNotContain(accountText, anonymous);

        var signedIn = await UserSession.SignedInAsync(f, Id("Google", "delete-user"));
        var account = await Body(await signedIn.GetAsync("/privacy/delete-data"));
        Assert.Contains(accountText, Between(account, "data-delete-account-link", "</a>"));
        Assert.DoesNotContain(signInText, account);
    }

    [Fact]
    public async Task RemovePlayer_form_hooks_kept()
    {
        using var f = new SiteFactory();
        var html = await Body(await new UserSession(f).GetAsync("/privacy/remove-player"));

        Assert.Contains("data-removal-form", html);
        Assert.Contains("name=\"governorId\"", html);
        Assert.Contains("name=\"reason\"", html);
        Assert.Contains("name=\"contact\"", html);
        Assert.Contains("rm-id", html);
        Assert.Contains("rm-reason", html);
        Assert.Contains("rm-contact", html);
        Assert.Contains("__RequestVerificationToken", html);
        Assert.DoesNotContain("k-btn--danger", html);
    }

    [Fact]
    public async Task RemovePlayer_invalid_post_shows_errors()
    {
        using var f = new SiteFactory();
        var s = new UserSession(f);
        var fields = new Dictionary<string, string>
        {
            ["governorId"] = Gid,
            ["reason"] = "",
            ["contact"] = "me@example.com",
        };

        var res = await s.PostFormAsync("/privacy/remove-player", "/privacy/remove-player", fields);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var html = await Body(res);
        // The reason box says it needs attention and the error sits under it; the id box, which was fine, does not.
        Assert.Contains("data-validation=\"Reason\"", html);
        var reason = Regex.Match(html, "<textarea[^>]*name=\"reason\"[^>]*>").Value;
        Assert.Contains("aria-invalid=\"true\"", reason);
        Assert.Contains("k-field-error", html);
        Assert.DoesNotContain("aria-invalid", Regex.Match(html, "<input[^>]*name=\"governorId\"[^>]*>").Value);
    }

    [Fact]
    public async Task Privacy_renders_arabic_summary_rtl()
    {
        using var f = NewFactory();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/privacy");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");

        var html = await Body(await f.CreateClient().SendAsync(req));

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("باختصار", html);
    }
}
