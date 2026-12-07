using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>A visitor opens the home page, reaches each of the five tabs, then switches language with the header's switcher.</summary>
[Collection(JourneyCollection.Name)]
public sealed class HomeJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Home_loads_reaches_every_tab_and_switches_language(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(HomeJourney), async journey =>
        {
            await journey.GotoAsync("/");
            await Expect(journey.Page.GetByRole(AriaRole.Heading, new() { Name = journey.Pick("Your kingdom at a glance", "مملكتك في لمحة"), Exact = true }))
                .ToBeVisibleAsync();

            // Each tab opens its own page; a tab that opens a menu holds the page to go to (see OpenTabAsync).
            await journey.OpenTabAsync("scout", "scout.search");
            await journey.OpenTabAsync("kvk", "kvk.warroom");
            await journey.OpenTabAsync("home", "home.schedule", "/events");
            await journey.OpenTabAsync("codes", "codes.list");
            await journey.OpenTabAsync("home", "home.command", "/");

            var other = language == "ar" ? "en" : "ar";
            await journey.SwitchLanguageAsync(other);
            await Expect(journey.Page.GetByRole(AriaRole.Heading, new() { Name = journey.Pick("Your kingdom at a glance", "مملكتك في لمحة"), Exact = true }))
                .ToBeVisibleAsync();
            Assert.Equal(other == "ar" ? "rtl" : "ltr", await journey.Page.EvaluateAsync<string>("document.documentElement.dir"));

            await journey.AssertCleanAsync();
        });
}
