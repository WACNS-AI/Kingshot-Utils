using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor opens the account, sign-up, Bear Hunt, gift-code, plan, privacy pages (the 404 and 429 pages answer with an error status, which the browser logs as a console error, so the tests and screenshots cover those). Opening a page checks it
/// (<see cref="JourneyPage.GotoAsync"/>): no console error, no failed response and no sideways scroll, so a wide table,
/// form or code at 390 px fails here, in English and in Arabic. The page's own width is read again explicitly.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class PublicAccountJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Visitor_and_player_open_every_page_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(PublicAccountJourney),
            async journey =>
            {
                var seeded = site.Seeded;
                string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
                string[] guest =
                [
                    "/signin",
                    "/plans",
                    "/privacy",
                    "/privacy/delete-data",
                    "/privacy/remove-player",
                    "/sign-ups",
                    $"/sign-ups/{seeded.SignupCode}",
                    "/bear-hunt",
                    $"/bear-hunt/{Id(seeded.HuntId)}",
                    "/gift-codes",
                ];
                foreach (var path in guest)
                    await AssertFitsAsync(journey, path, width, language);

                await SignInJourney.SignInAsSeededUserAsync(journey);
                foreach (var path in new[] { "/account", "/gift-codes/me" })
                    await AssertFitsAsync(journey, path, width, language);

                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_opens_the_watchlist_and_quiet_members_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(PublicAccountJourney) + "-owner",
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/admin/login");
                await page.GetByLabel(journey.Pick("Password", "كلمة المرور"), new() { Exact = true }).FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));

                foreach (var path in new[] { "/watchlist", "/history/quiet" })
                    await AssertFitsAsync(journey, path, width, language);

                await journey.AssertCleanAsync();
            }
        );

    private static async Task AssertFitsAsync(JourneyPage journey, string path, int width, string language)
    {
        await journey.GotoAsync(path);
        var sizes = await journey.Page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]");
        Assert.True(
            sizes[0] <= sizes[1],
            $"{path} at {width}px in {language}: scrollWidth {sizes[0]} is wider than the window {sizes[1]}"
        );
    }
}
