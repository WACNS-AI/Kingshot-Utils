using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>A visitor searches for a player by name, picks the suggestion and lands on the player's profile.</summary>
[Collection(JourneyCollection.Name)]
public sealed class FindPlayerJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Typing_a_name_suggests_the_player_and_opens_the_profile(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(FindPlayerJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/players");

            await page.GetByLabel(journey.Pick("Governor ID or name", "رقم الحاكم أو الاسم"), new() { Exact = true })
                .FillAsync(SeededSite.PlayerName);
            await page.GetByRole(AriaRole.Option, new() { Name = SeededSite.PlayerName }).ClickAsync();

            await Expect(page).ToHaveURLAsync(new Regex($"/players/{SeededSite.PlayerId}$"));
            await journey.CheckPageAsync();
            await Expect(page.GetByText(SeededSite.PlayerName, new() { Exact = true }).First).ToBeVisibleAsync();

            await journey.AssertCleanAsync();
        });
}
