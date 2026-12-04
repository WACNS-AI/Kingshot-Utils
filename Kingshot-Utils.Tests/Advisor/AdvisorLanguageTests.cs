using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>
/// The advisor in Arabic: the plan's sentences, labels and choices come from the Arabic table, while its numbers read exactly as
/// in English; no string-table key shows through in either language; and a refused save names the fix in the reader's
/// language at the field, with that field's section open.
/// </summary>
public sealed class AdvisorLanguageTests
{
    private const string Arabic = "c%3Dar%7Cuic%3Dar";

    private static SiteFactory NewSite() =>
        TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(services =>
                services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero)))
            );

    /// <summary>Everything the page says inside main, form labels included, as text.</summary>
    private static string PageText(string html) =>
        Regex
            .Replace(
                WebUtility.HtmlDecode(
                    Regex.Replace(Regex.Match(html, "<main\\b.*?</main>", RegexOptions.Singleline).Value, "<[^>]+>", " ")
                ),
                "\\s+",
                " "
            )
            .Trim();

    [Fact]
    public async Task In_arabic_the_plan_reads_in_arabic_with_the_same_numbers()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-arabic"));
        Assert.Equal(
            HttpStatusCode.Redirect,
            (await AdvisorResultsPinTests.SaveAsync(player, AdvisorResultsPinTests.ChecklistEntries())).StatusCode
        );

        player.SetCookie(".AspNetCore.Culture", Arabic);
        var html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        var plan = AdvisorResultsPinTests.ResultText(html);

        // The numbers of the English pin, unchanged.
        foreach (var number in new[] { "900", "89", "850", "230", "9,000,000", "50,000,000", "4,000,000" })
            Assert.Contains(number, plan);
        // The sentences and labels are Arabic: the next step, the promotion advice (its time in the Arabic pattern), the steps.
        Assert.Contains("الخطوة التالية", plan);
        Assert.Contains("رقِّ 100 من الرماة من T7 إلى T8 عند 2026-11-27 12:00 UTC", plan);
        Assert.Contains("ارفع السفارة وميدان الرماية إلى المستوى 25.", plan);
        Assert.Contains("ميدان الرماية 24 مكتملة", plan);
        Assert.Contains("مركز المدينة 26 قيد الانتظار", plan);
        Assert.Contains("الخبز 9,000,000", plan);
        Assert.Contains("Hall of Governors · 2026-11-27 11:00 UTC · مؤكدة في اللعبة", plan);
        Assert.DoesNotContain("Next step", plan);
        Assert.DoesNotContain("Promote", plan);
        // A time inside an Arabic sentence is isolated left to right.
        Assert.Contains("⁦2026-11-27 12:00 UTC⁩", html);
        // The choices of a select are Arabic too, and still post the enum's number.
        Assert.Contains("""<option selected="selected" value="2">مكافآت الفعاليات</option>""", html);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task No_string_table_key_shows_on_the_page(string language)
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-keys-" + language));
        var entered = AdvisorResultsPinTests.RouteEntries();
        foreach (var (name, value) in AdvisorResultsPinTests.ChecklistEntries())
            entered.TryAdd(name, value);
        Assert.Equal(HttpStatusCode.Redirect, (await AdvisorResultsPinTests.SaveAsync(player, entered)).StatusCode);
        if (language == "ar")
            player.SetCookie(".AspNetCore.Culture", Arabic);

        var text = PageText(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync());
        Assert.DoesNotMatch(new Regex("Advisor\\.[A-Z]"), text);
    }

    [Theory]
    [InlineData("en", "Enter a number from 1 to 30.", "Enter a number from 0 to 10,000,000.")]
    [InlineData("ar", "أدخل رقمًا من 1 إلى 30.", "أدخل رقمًا من 0 إلى 10,000,000.")]
    public async Task A_refused_save_names_the_fix_at_the_field_and_opens_its_section(string language, string townCenter, string troops)
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-refused-" + language));
        if (language == "ar")
            player.SetCookie(".AspNetCore.Culture", Arabic);

        var refused = await AdvisorResultsPinTests.SaveAsync(
            player,
            new Dictionary<string, string> { ["Account.TownCenter"] = "45", ["Account.Troops[2].Cavalry"] = "-5" }
        );
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        var html = await refused.Content.ReadAsStringAsync();

        Assert.Contains("role=\"alert\"", html);
        // The Town Center field shows its own message and is marked; its section (buildings) is open.
        Assert.Matches(new Regex("<details[^>]*id=\"advisor-buildings\"[^>]*open"), html);
        Assert.Matches(new Regex("<input(?=[^>]*name=\"Account.TownCenter\")(?=[^>]*aria-invalid=\"true\")"), html);
        Assert.Contains(townCenter, html);
        // The troops grid opens and marks the one bad cell.
        Assert.Matches(new Regex("<details[^>]*id=\"advisor-troops\"[^>]*open"), html);
        Assert.Matches(new Regex("<input(?=[^>]*name=\"Account.Troops\\[2\\].Cavalry\")(?=[^>]*aria-invalid=\"true\")"), html);
        Assert.Contains(troops, html);
        // A section without a problem stays folded.
        Assert.DoesNotMatch(new Regex("<details[^>]*id=\"advisor-bonuses\"[^>]*open"), html);
    }
}
