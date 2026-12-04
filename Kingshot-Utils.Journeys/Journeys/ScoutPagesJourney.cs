using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor opens every Scout page: the hub with each tab, the player, alliance and kingdom pages, both compare pages, both
/// searches and a leaderboard. Opening a page checks it (<see cref="JourneyPage.GotoAsync"/>): no console error, no failed
/// response and no sideways scroll, so a table or form that pushes the page wider than a phone fails here, in English and in
/// Arabic. The page's own width is read again explicitly, then the lookup form is used the way a visitor uses it.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ScoutPagesJourney(JourneySite site, Browser browser)
{
    private static readonly string[] Pages =
    [
        "/scout?type=players&compare=1",
        "/scout?type=alliances&compare=1",
        "/scout?type=kingdoms",
        $"/players/{SeededSite.PlayerId}",
        "/players/search?q=Man",
        "/players/compare?ids=134423818,182042648,177028650",
        $"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}",
        "/alliances/search?q=NAM",
        "/alliances/compare?a=1241:NAM&b=1250:XyZ",
        "/kingdoms",
        $"/kingdoms/{SeededSite.KingdomId}",
        $"/kingdoms/{SeededSite.KingdomId}/boards/{SeededSite.BoardSlug}",
    ];

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Visitor_opens_every_scout_page_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ScoutPagesJourney),
            async journey =>
            {
                var page = journey.Page;
                foreach (var path in Pages)
                {
                    await journey.GotoAsync(path);
                    var (scroll, inner) = await page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]")
                        is [var s, var i]
                        ? (s, i)
                        : (0, 0);
                    Assert.True(scroll <= inner, $"{path} at {width}px in {language}: scrollWidth {scroll} is wider than the window {inner}");
                }

                // The lookup form, used the way a visitor uses it: type the id, press the button, land on the profile.
                await journey.GotoAsync("/scout?type=players");
                await page.GetByLabel(journey.Pick("Governor ID or name", "رقم الحاكم أو الاسم"), new() { Exact = true }).FillAsync(SeededSite.PlayerId);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Look up", "ابحث"), Exact = true }).First.ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex($"/players/{SeededSite.PlayerId}$"));

                await journey.AssertCleanAsync();
            }
        );
}
