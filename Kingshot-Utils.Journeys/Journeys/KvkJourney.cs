using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>A visitor opens KvK, which goes to the home kingdom's KvK page, and sees its matchup against the opponent.</summary>
[Collection(JourneyCollection.Name)]
public sealed class KvkJourney(JourneySite site, Browser browser)
{
    /// <summary>The opponent kingdom in the seeded KvK matchup (kvk.json).</summary>
    private const int OpponentKingdomId = 1305;

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Kvk_opens_the_home_kingdom_and_shows_its_matchup(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(KvkJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/");
            await journey.OpenTabAsync("kvk", "kvk.warroom");

            await Expect(page).ToHaveURLAsync(new Regex($"/kvk/{SeededSite.KingdomId}$"));
            var matchup = page.Locator("[data-block='scores']");
            await Expect(matchup).ToBeVisibleAsync();
            await Expect(matchup.Locator("[data-side='home']"))
                .ToContainTextAsync(journey.Pick($"Kingdom {SeededSite.KingdomId}", $"المملكة {SeededSite.KingdomId}"));
            await Expect(matchup.Locator("[data-side='opponent']"))
                .ToContainTextAsync(journey.Pick($"Kingdom {OpponentKingdomId}", $"المملكة {OpponentKingdomId}"));

            await journey.AssertCleanAsync();
        });
}
