using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens each community and gift-code admin page. Opening a page checks it (<see cref="JourneyPage.GotoAsync"/>):
/// no console error, no failed response and no sideways scroll, so a wide table or form that pushes the page wider than the
/// screen at 390 px fails here, in English and in Arabic. The page's own width is read again explicitly.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class AdminCommunityJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_opens_every_community_page_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(AdminCommunityJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/admin/login");
                await journey.PasswordField
                    .FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));

                string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
                var seeded = site.Seeded;
                string[] pages =
                [
                    "/admin/events",
                    $"/admin/events/{Id(seeded.EventId)}",
                    $"/admin/events/{Id(seeded.EventId)}/signups/{Id(seeded.SignupId)}",
                    "/admin/event-types",
                    "/admin/event-types/new",
                    "/admin/event-types/1",
                    "/admin/bear-hunt",
                    $"/admin/bear-hunt/{Id(seeded.HuntId)}",
                    $"/admin/bear-hunt/{Id(seeded.HuntId)}/import",
                    "/admin/gift-codes",
                    "/admin/gift-redeem",
                    "/admin/gift-redeem/proxies",
                    "/admin/gift-redeem/exits",
                    "/admin/gift-redeem/limits",
                    $"/admin/gift-redeem/code/{Id(seeded.GiftCodeId)}/claims?status=success",
                ];
                foreach (var path in pages)
                {
                    await journey.GotoAsync(path);
                    var (scroll, inner) = await page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, window.innerWidth]")
                        is [var s, var i]
                        ? (s, i)
                        : (0, 0);
                    Assert.True(
                        scroll <= inner,
                        $"{path} at {width}px in {language}: scrollWidth {scroll} is wider than the window {inner} ({await journey.WideElementsAsync()})"
                    );
                }

                await journey.AssertCleanAsync();
            }
        );
}
