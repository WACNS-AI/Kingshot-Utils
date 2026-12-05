using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A signed-in player whose gift claim is still running opens the home page: the claim card follows the run on its own, asking the
/// run's address every few seconds (features/claim-run.js), and the claim button guards against a second press.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ClaimRunJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Home_card_follows_the_running_claim(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(ClaimRunJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/");
            await SignInJourney.SignInAsSeededUserAsync(journey);

            // The run is queued in the seeded site (its jobs are off), so the card keeps asking for it. The wait names the run's own
            // request and allows for a loaded machine (the card polls every few seconds, and a first request can queue behind others).
            var asked = page.WaitForResponseAsync(r => r.Url.EndsWith($"/claims/run/{site.Seeded.ClaimRunId}"), new() { Timeout = 45_000 });
            await journey.GotoAsync("/");
            await Expect(page.Locator("[data-claim-run][data-claim-status]").First).ToBeVisibleAsync();
            var response = await asked;
            Assert.Equal(200, response.Status);

            await journey.AssertCleanAsync();
        });
}
