using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens each site and security page. Opening a page checks it (<see cref="JourneyPage.GotoAsync"/>): no console error, no
/// failed response and no sideways scroll, so a wide table, filter or settings grid that pushes the page wider than the screen at 390 px
/// fails here, in English and in Arabic. The page's own width is read again explicitly. A confirm on the overview opens and closes.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class AdminSiteJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_opens_every_site_and_security_page_without_sideways_scroll(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(AdminSiteJourney),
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
                    "/admin",
                    "/admin/status",
                    "/admin/settings",
                    "/admin/controls",
                    "/admin/password",
                    "/admin/traffic",
                    "/admin/traffic?open=paths,countries,devices,browsers,systems,statuses,ips,referers",
                    "/admin/blocking",
                    "/admin/audit",
                    "/admin/errors",
                    $"/admin/errors/{Id(seeded.ErrorId)}",
                    "/admin/logs",
                    $"/admin/trace/{SeededSite.TraceId}",
                    "/admin/site-log",
                    $"/admin/site-log/{Id(seeded.SiteLogId)}",
                ];
                async Task OpenWithoutSidewaysScrollAsync(string path)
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

                foreach (var path in pages)
                    await OpenWithoutSidewaysScrollAsync(path);

                // A job's button asks first (a fresh site has the crawler off, so its "turn on" always asks): the summary opens the
                // question with the real button, and pressing it again closes it.
                await journey.GotoAsync("/admin");
                var confirm = page.Locator("details.k-confirm > summary").First;
                await confirm.ClickAsync();
                await Expect(page.Locator("details.k-confirm[open] button[type=submit]").First).ToBeVisibleAsync();
                await confirm.ClickAsync();
                await Expect(page.Locator("details.k-confirm[open]")).ToHaveCountAsync(0);

                // The claim page belongs to a signed-in account that is not an owner yet.
                await SignInJourney.SignInAsSeededUserAsync(journey);
                await OpenWithoutSidewaysScrollAsync("/admin/claim");

                await journey.AssertCleanAsync();
            }
        );
}
