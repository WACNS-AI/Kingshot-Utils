using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>A visitor opens the gift codes from the More menu and sees the seeded code with its copy control.</summary>
[Collection(JourneyCollection.Name)]
public sealed class GiftCodesJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Gift_codes_list_shows_the_active_code_with_its_copy_control(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(GiftCodesJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/");
            await journey.OpenTabAsync("codes", "codes.list");

            await Expect(page).ToHaveURLAsync(new Regex("/gift-codes$"));
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = journey.Pick("Gift codes", "رموز الهدايا"), Exact = true }))
                .ToBeVisibleAsync();
            var card = page.Locator($"[data-giftcode='{SeededSite.GiftCodeText}']");
            await Expect(card).ToBeVisibleAsync();
            await Expect(card.GetByRole(AriaRole.Button, new() { Name = journey.Pick($"Copy {SeededSite.GiftCodeText}", $"نسخ {SeededSite.GiftCodeText}") }))
                .ToBeVisibleAsync();

            await journey.AssertCleanAsync();
        });
}
