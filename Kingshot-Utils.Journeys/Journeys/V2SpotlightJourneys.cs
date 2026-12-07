using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The spotlight search, started from a page of the shell (the Intel page has its own "/": it focuses its field). On a desktop it opens with
/// "/" (nothing has the focus), on a phone from the button above the tab bar. The visitor types the seeded player's name, moves to
/// the first result with the arrow key and presses Enter: the player's profile opens. Escape closes the dialog and, on a phone,
/// gives the focus back to the button. Run in English and Arabic at the phone and desktop widths.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class V2SpotlightJourneys(JourneySite site, Browser browser)
{
    private static async Task OpenAsync(JourneyPage journey)
    {
        var page = journey.Page;
        if (journey.Width >= JourneyPage.TabletWidth)
            await page.Keyboard.PressAsync("/");
        else
            await page.Locator(".k-tabbar .k-spot-btn").ClickAsync();
        await Expect(page.Locator("#k-spotlight")).ToBeVisibleAsync();
        await Expect(page.Locator("#k-spot-input")).ToBeFocusedAsync();
    }

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Typing_a_name_in_the_spotlight_and_pressing_enter_opens_the_profile(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(V2SpotlightJourneys),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/gift-codes");
                await OpenAsync(journey);

                var input = page.Locator("#k-spot-input");
                Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
                await input.PressSequentiallyAsync(SeededSite.PlayerName);

                var first = page.Locator("#k-spotlight [role=option]").First;
                await Expect(first).ToBeVisibleAsync();
                await Expect(input).ToHaveAttributeAsync("aria-expanded", "true");
                await input.PressAsync("ArrowDown");
                await Expect(first).ToHaveAttributeAsync("aria-selected", "true");
                var id = await first.GetAttributeAsync("id");
                await Expect(input).ToHaveAttributeAsync("aria-activedescendant", id!);
                await Expect(first).ToContainTextAsync(SeededSite.PlayerName);

                // The dialog stays inside the screen.
                var box = await page.Locator("#k-spotlight").BoundingBoxAsync();
                Assert.NotNull(box);
                Assert.True(box.X >= 0 && box.X + box.Width <= width, "the spotlight stays inside the screen");

                await input.PressAsync("Enter");
                await Expect(page).ToHaveURLAsync(new Regex($"/players/{SeededSite.PlayerId}$"));
                await journey.CheckPageAsync();
                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Escape_closes_the_spotlight_and_returns_the_focus(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(V2SpotlightJourneys),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/intel");
                // The Intel page focuses its own field on a device with a hover pointer; "/" would type into it, so start from nothing focused.
                await page.EvaluateAsync("document.activeElement && document.activeElement.blur()");
                await OpenAsync(journey);
                await page.Keyboard.PressAsync("Escape");
                await Expect(page.Locator("#k-spotlight")).Not.ToBeVisibleAsync();
                if (width < JourneyPage.TabletWidth)
                    await Expect(page.Locator(".k-tabbar .k-spot-btn")).ToBeFocusedAsync();

                // Ctrl+K opens it from anywhere, even from a field.
                await page.Locator("#search-q").FocusAsync();
                await page.Keyboard.PressAsync("Control+k");
                await Expect(page.Locator("#k-spotlight")).ToBeVisibleAsync();
                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Typing_kvk_in_the_spotlight_offers_the_KvK_page_in_either_language(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(V2SpotlightJourneys),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/gift-codes");
                await OpenAsync(journey);
                await page.Locator("#k-spot-input").PressSequentiallyAsync("kvk");
                await Expect(page.Locator("#k-spotlight a[role=option][href$='/kvk']").First).ToBeVisibleAsync();
                await journey.AssertCleanAsync();
            }
        );
}
