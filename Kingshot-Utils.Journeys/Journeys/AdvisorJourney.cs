using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Journeys.Screens;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A signed-in visitor fills in the advisor and saves: the page comes back with a plan (an upgrade route, a promotion comparison
/// and event guidance), with no console error and no sideways scroll, in English and Arabic at a phone and a desktop width. The
/// same filled-in page is what the screenshot run saves as <c>advisor-results</c> (the plain <c>user:/advisor</c> line in
/// <c>screens.txt</c> shows the empty page).
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class AdvisorJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Visitor_saves_the_advisor_and_reads_a_plan(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(AdvisorJourney),
            async journey =>
            {
                await FillAndSaveAsync(journey, $"advisor-journey-{width}-{language}");
                var page = journey.Page;

                // The route's steps and the promotion's numbers come from the entries; they read the same in both languages.
                var main = page.Locator("main");
                await Expect(main).ToContainTextAsync("26");
                await Expect(main).ToContainTextAsync("900");
                await Expect(main).ToContainTextAsync("Hall of Governors");
                await journey.AssertCleanAsync();
            }
        );

    [ScreenshotFact]
    public async Task Capture_the_advisor_with_a_plan_at_each_layout()
    {
        var folder = Environment.GetEnvironmentVariable(ScreenshotFactAttribute.FolderVariable)!;
        Directory.CreateDirectory(folder);
        foreach (var width in new[] { JourneyPage.PhoneWidth, JourneyPage.TabletWidth, JourneyPage.DesktopWidth })
        foreach (var language in new[] { "en", "ar" })
            await JourneyPage.RunAsync(
                browser,
                site.BaseUrl,
                width,
                language,
                "Screenshot-advisor-results",
                async journey =>
                {
                    await FillAndSaveAsync(journey, $"advisor-shot-{width}-{language}");
                    await journey.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
                    await journey.Page.EvaluateAsync("document.fonts.ready.then(() => true)");
                    await journey.Page.AddStyleTagAsync(
                        new PageAddStyleTagOptions
                        {
                            Content =
                                ".tabbar { position: sticky !important; top: auto !important; bottom: auto !important; } .shell { position: static !important; }",
                        }
                    );
                    await journey.Page.ScreenshotAsync(
                        new PageScreenshotOptions
                        {
                            Path = Path.Combine(folder, $"advisor-results-{width}-{language}.png"),
                            FullPage = true,
                            Animations = ScreenshotAnimations.Disabled,
                            Mask = [journey.Page.Locator(".clock"), journey.Page.Locator("time[data-local]")],
                        }
                    );
                    // The same page with every section unfolded, to check the fields, the troops grid and the buttons.
                    await journey.Page.EvaluateAsync("document.querySelectorAll('main details').forEach(d => d.open = true)");
                    await journey.Page.ScreenshotAsync(
                        new PageScreenshotOptions
                        {
                            Path = Path.Combine(folder, $"advisor-form-open-{width}-{language}.png"),
                            FullPage = true,
                            Animations = ScreenshotAnimations.Disabled,
                            Mask = [journey.Page.Locator(".clock"), journey.Page.Locator("time[data-local]")],
                        }
                    );
                }
            );
    }

    /// <summary>
    /// Signs in a visitor of its own (so the seeded visitor's empty advisor stays empty for the screenshot run), fills the form
    /// by field name and saves it. The values are set by script because most sections start folded; the save is the form's own
    /// submit, so the browser posts exactly what the page holds.
    /// </summary>
    private static async Task FillAndSaveAsync(JourneyPage journey, string key)
    {
        await SignInAsync(journey, key);
        await journey.GotoAsync("/advisor");

        var now = DateTime.UtcNow;
        string At(double hours) => now.AddHours(hours).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string>
        {
            ["Account.GovernorName"] = "Seeded Governor",
            ["Account.TownCenter"] = "25",
            ["Account.Embassy"] = "24",
            ["Account.Range"] = "24",
            ["Account.Bread"] = "60000000",
            ["Account.Wood"] = "70000000",
            ["Account.Stone"] = "9000000",
            ["Account.Iron"] = "3000000",
            ["Account.GeneralMinutes"] = "600",
            ["Account.TrainingMinutes"] = "400",
            ["Account.ConstructionSpeed"] = "20",
            ["Account.Priority"] = "2",
            ["Account.UpgradeGoal.Target"] = "1",
            ["Account.UpgradeGoal.TroopType"] = "2",
            ["Account.UpgradeGoal.Builders"] = "2",
            ["Account.UpgradeGoal.DeadlineUtc"] = At(24 * 21),
            ["Account.Promotion.TroopType"] = "2",
            ["Account.Promotion.SourceTier"] = "7",
            ["Account.Promotion.TargetTier"] = "8",
            ["Account.Promotion.Count"] = "100",
            ["Account.Promotion.Bread"] = "100",
            ["Account.Promotion.Wood"] = "200",
            ["Account.Promotion.Stone"] = "0",
            ["Account.Promotion.Iron"] = "0",
            ["Account.Promotion.DurationMinutes"] = "74",
            ["Account.Promotion.PointsPerTroop"] = "9",
            ["Account.Promotion.CurrentPoints"] = "1200",
            ["Account.Promotion.TargetPoints"] = "2000",
            ["Account.Promotion.StartsUtc"] = At(-1),
            ["Account.Promotion.EndsUtc"] = At(2),
            ["Account.Troops[6].Archers"] = "200",
            ["Account.EventName"] = "Hall of Governors",
            ["Account.EventStartUtc"] = At(-2),
            ["Account.EventEndUtc"] = At(10),
        };
        string[] ticked = ["Account.Promotion.ScoringConfirmed", "Account.EventConfirmed"];

        // The save answers with a redirect back to the page; wait for that new page, not the one the form was on.
        await journey.Page.RunAndWaitForNavigationAsync(
            () =>
                journey.Page.EvaluateAsync(
            """
            ([values, ticked]) => {
                const form = document.querySelector('form[action="/advisor"]');
                for (const [name, value] of Object.entries(values)) {
                    const field = form.querySelector(`[name="${name}"]:not([type=hidden])`);
                    if (!field) throw new Error('no field ' + name);
                    field.value = value;
                }
                for (const name of ticked) form.querySelector(`input[type=checkbox][name="${name}"]`).checked = true;
                form.requestSubmit();
            }
            """,
            new object[] { values, ticked }
                ),
            new PageRunAndWaitForNavigationOptions { UrlRegex = new Regex("/advisor$"), WaitUntil = WaitUntilState.Load }
        );
        await journey.CheckPageAsync();
        // Opened again, the page shows what was stored (a refused save would only have echoed the entries back).
        await journey.GotoAsync("/advisor");
        await Expect(journey.Page.Locator("[name='Account.GovernorName']")).ToHaveValueAsync("Seeded Governor");
    }

    private static async Task SignInAsync(JourneyPage journey, string key)
    {
        var form =
            $"provider=Google&key={Uri.EscapeDataString(key)}&name=Advisor%20Visitor&email={Uri.EscapeDataString(key)}%40example.test&verified=true";
        var response = await journey.Page.Context.APIRequest.PostAsync(
            journey.BaseUrl + "/__test/signin",
            new APIRequestContextOptions
            {
                Headers = new Dictionary<string, string> { ["Content-Type"] = "application/x-www-form-urlencoded" },
                DataString = form,
            }
        );
        Assert.True(response.Ok, $"The test sign-in endpoint answered {response.Status}.");
        // The test endpoint's cookie is stored for its own path; the site needs it on every page.
        var issued = (await journey.Page.Context.CookiesAsync()).Single(c => c.Name == UserSession.UserCookie);
        await journey.Page.Context.AddCookiesAsync([
            new Cookie
            {
                Name = issued.Name,
                Value = issued.Value,
                Url = journey.BaseUrl,
                HttpOnly = true,
            },
        ]);
    }
}
