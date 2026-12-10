using System.Globalization;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor opens Home, the KvK pages and the events pages. Opening a page checks it (<see cref="JourneyPage.GotoAsync"/>): no
/// console error, no failed response and no sideways scroll. The page's own width is read again explicitly, so a table or a
/// form that pushes the page wider than a 390 px phone fails here, in English and in Arabic.
/// </summary>
public sealed class PublicHomeJourney(JourneySite site, Browser browser) : IJourney
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Home_kvk_and_events_open_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(PublicHomeJourney),
            async journey =>
            {
                var page = journey.Page;
                var kid = SeededSite.KingdomId.ToString(CultureInfo.InvariantCulture);
                string[] guestPages = ["/", "/appearance", "/intel", "/intel/compare", "/kvk", $"/kvk/{kid}", "/kvk/matchups", "/schedule", $"/schedule?kingdom={kid}&view=week"];
                foreach (var path in guestPages)
                    await AssertFitsAsync(journey, path, width, language);

                // The schedule of the home kingdom (S7-a replaced /events): the Now view always lists the next daily reset under Next up.
                await journey.GotoAsync($"/schedule?kingdom={kid}&view=now");
                await Expect(page.Locator("[data-schedule-list] [data-schedule-row]").First).ToBeVisibleAsync();

                // The personal home (a linked visitor sees their own block and the gift card).
                await journey.GotoAsync("/");
                await SignInJourney.SignInAsSeededUserAsync(journey);
                await AssertFitsAsync(journey, "/", width, language);

                await journey.AssertCleanAsync();
            }
        );

    private static async Task AssertFitsAsync(JourneyPage journey, string path, int width, string language)
    {
        await journey.GotoAsync(path);
        var (scroll, inner) = await journey.Page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]")
            is [var s, var i]
            ? (s, i)
            : (0, 0);
        Assert.True(scroll <= inner, $"{path} at {width}px in {language}: scrollWidth {scroll} is wider than the window {inner}");
    }
}
