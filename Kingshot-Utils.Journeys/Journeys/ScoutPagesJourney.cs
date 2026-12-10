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
public sealed class ScoutPagesJourney(JourneySite site, Browser browser) : IJourney
{
    private static readonly string[] Pages =
    [
        "/intel/compare?type=players",
        "/intel/compare?type=alliances",
        $"/players/{SeededSite.PlayerId}",
        "/intel?type=players&q=Man",
        "/players/compare?ids=134423818,182042648,177028650",
        $"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}",
        "/intel?type=alliances&q=NAM",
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

                // The search, used the way a visitor uses it (S3-c): type a name, press the button, open the first player.
                await journey.GotoAsync("/intel?type=players");
                await page.Locator("#search-q").FillAsync("Man");
                await page.Locator("[data-intel-form] button[type=submit]").First.ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex(@"/intel\?.*q=Man"));
                await page.Locator("[data-search-group=players] a.k-row").First.ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex(@"/players/\d+$"));

                await journey.AssertCleanAsync();
            }
        );

    /// <summary>On a phone the alliance roster starts in the first screen, under one hero that shows the power once.</summary>
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Alliance_page_leads_with_its_roster(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ScoutPagesJourney) + "Alliance",
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}");
                Assert.Equal(1, await page.Locator("[data-stat=power]").CountAsync());
                Assert.Equal(0, await page.Locator(".k-pass").CountAsync());
                // The power figure is painted text, not a filled rectangle: its clip is "text" and it has width.
                var clip = await page.Locator("[data-stat=power] .k-stat__value").EvaluateAsync<string>("e => getComputedStyle(e).backgroundClip");
                Assert.Equal("text", clip);
                Assert.True(await page.Locator("[data-stat=power] .k-stat__value").IsVisibleAsync());
                var title = (await page.Locator("h1#alliance-title").InnerTextAsync()).Trim();
                Assert.False(string.IsNullOrWhiteSpace(title));
                if (width <= JourneyPage.PhoneWidth)
                {
                    // The header strip (S7-b) is one dismissible line of chrome; the roster still leads once it is counted.
                    var strip = await page.Locator(".k-daystrip").CountAsync() > 0
                        ? await page.Locator(".k-daystrip").First.EvaluateAsync<double>("e => e.getBoundingClientRect().height")
                        : 0;
                    var viewport = page.ViewportSize!.Height + strip;
                    var headTop = await page.Locator("#roster-title").EvaluateAsync<double>("e => e.getBoundingClientRect().top");
                    // The pulse strip (S4-e) sits between the hero and the roster, so the first member row, not the second, must be in the first screen.
                    var rowTop = await page.Locator("tr.k-ally-member").Nth(0).EvaluateAsync<double>("e => e.getBoundingClientRect().top");
                    Assert.True(headTop < viewport, $"roster heading at {headTop}px, viewport {viewport}px");
                    Assert.True(rowTop < viewport, $"first member row at {rowTop}px, viewport {viewport}px");
                    var heroBottom = await page.Locator(".k-ally-hero").EvaluateAsync<double>("e => e.getBoundingClientRect().height");
                    Assert.True(heroBottom <= 360, $"hero is {heroBottom}px tall");
                }

                await journey.AssertCleanAsync();
            }
        );
}
