using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor reads the transfer pages (kingdom feeds spec §4): the kingdom page's section, the kingdom's list of who came and left,
/// and the ranking, and the owner opens the feeds' admin page on a phone. The seeded site has the feed on, two settled months, the newer with two
/// groups, the first holding the home kingdom and one arrival there. Opening a page checks it (<see cref="JourneyPage.GotoAsync"/>): no
/// console error, no failed response, no sideways scroll and the right text direction.
/// </summary>
public sealed class TransfersJourney(JourneySite site, Browser browser) : IJourney
{
    private static readonly string KingdomPath = $"/kingdoms/{SeededSite.KingdomId}";
    private static readonly string ListPath = $"{KingdomPath}/transfers";
    private static readonly string RankingPath = $"/transfers/{SeededSite.TransfersMonth}";

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Visitor_goes_from_the_kingdom_page_to_the_full_list_and_switches_lists(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(TransfersJourney) + "Kingdom",
            async journey =>
            {
                var page = journey.Page;
                var month = SeededSite.TransfersMonth;

                await journey.GotoAsync(KingdomPath);
                await page.Locator($"[data-block=transfers] a[href='{ListPath}?month={month}']").ClickAsync();
                await ArrivedAsync(journey, $"{ListPath}?month={month}");
                var rows = page.Locator("[data-transfer-row]");
                await Expect(rows).ToHaveCountAsync(1);

                // The page has two rows of tabs: the months, then Came in and Left.
                var lists = page.Locator("main nav.k-tabs").Nth(1);
                await lists.Locator("a[href$='show=out']").ClickAsync();
                await ArrivedAsync(journey, $"{ListPath}?month={month}&show=out");
                await Expect(lists.Locator("a[href$='show=out']")).ToHaveAttributeAsync("aria-current", "page");
                await Expect(rows).ToHaveCountAsync(0);

                await page.Locator("main nav.k-tabs").Nth(1).Locator("a[href$='show=in']").ClickAsync();
                await ArrivedAsync(journey, $"{ListPath}?month={month}&show=in");
                await Expect(rows).ToHaveCountAsync(1);

                // The month picker, by keyboard, from an address without a month: it keeps the open list.
                await journey.GotoAsync($"{ListPath}?show=out");
                await OpenByKeyboardAsync(page, page.Locator("main nav.k-tabs").Nth(0).Locator($"a[href*='month={month}']"));
                await ArrivedAsync(journey, $"{ListPath}?month={month}&show=out");

                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Visitor_reads_the_ranking_by_group_and_picks_the_month_by_keyboard(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(TransfersJourney) + "Ranking",
            async journey =>
            {
                var page = journey.Page;
                var home = page.Locator($"[data-transfer-kid='{SeededSite.KingdomId}']");

                await journey.GotoAsync(RankingPath);
                await Expect(home).ToHaveCountAsync(1);

                // The page has two rows of tabs: the months, then all groups and each group.
                await page.Locator("main nav.k-tabs").Nth(1).Locator("a[href$='group=6']").ClickAsync();
                await ArrivedAsync(journey, $"{RankingPath}?group=6");
                await Expect(page.Locator("main nav.k-tabs").Nth(1).Locator("a[href$='group=6']")).ToHaveAttributeAsync("aria-current", "page");
                await Expect(home).ToHaveCountAsync(1);

                await page.Locator("main nav.k-tabs").Nth(1).Locator($"a[href='{RankingPath}']").ClickAsync();
                await ArrivedAsync(journey, RankingPath);

                // The month picker, by keyboard, from a group's view: a month shows all its groups.
                await journey.GotoAsync($"{RankingPath}?group=6");
                await OpenByKeyboardAsync(page, page.Locator("main nav.k-tabs").Nth(0).Locator($"a[href='{RankingPath}']"));
                await ArrivedAsync(journey, RankingPath);

                await journey.AssertCleanAsync();
            }
        );

    /// <summary>Only looks at the page: its test read button makes real calls on a live site, so no journey presses it.</summary>
    [JourneyTheory]
    [InlineData(JourneyPage.PhoneWidth, "ar")]
    public Task Owner_opens_the_kingdom_feeds_page_on_a_phone(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(TransfersJourney) + "Admin",
            async journey =>
            {
                await ArabicEveryRouteJourney.SignInOwnerAsync(journey);
                await journey.GotoAsync("/admin/kingdom-feeds");
                await Expect(journey.Page.Locator("[data-feed=transfers]")).ToBeVisibleAsync();
                await journey.AssertCleanAsync();
            }
        );

    /// <summary>Waits for the address a click or a key leads to, then checks the page there.</summary>
    private static async Task ArrivedAsync(JourneyPage journey, string path)
    {
        await Expect(journey.Page).ToHaveURLAsync(new Regex(Regex.Escape(path) + "$"));
        await journey.CheckPageAsync();
    }

    /// <summary>Presses Tab from the top of the page until <paramref name="link"/> has the focus, then Enter.</summary>
    private static async Task OpenByKeyboardAsync(IPage page, ILocator link)
    {
        // The header, the menu and the page's own links come first; this many presses is far past all of them.
        const int MostPresses = 80;
        for (var i = 0; i < MostPresses; i++)
        {
            await page.Keyboard.PressAsync("Tab");
            if (await link.EvaluateAsync<bool>("element => element === document.activeElement"))
            {
                await page.Keyboard.PressAsync("Enter");
                return;
            }
        }

        Assert.Fail($"The month link on {page.Url} did not get the focus in {MostPresses} presses of Tab.");
    }
}
