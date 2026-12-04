using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens the data wipe and the key list and meets the confirms: the wipe asks, shows the typed-word field and its
/// button, and nothing scrolls sideways on a phone, in either language. Opened states are saved when <c>SCREENSHOTS_DIR</c> is set.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class DataSourcesJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_opens_the_wipe_and_key_confirms(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(DataSourcesJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/admin/login");
                await page.GetByLabel(journey.Pick("Password", "كلمة المرور"), new() { Exact = true }).FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));

                await journey.GotoAsync("/admin/data/reset");
                var confirm = page.Locator("form[data-reset-form] details.kc-confirm");
                await confirm.Locator("summary").ClickAsync();
                await Expect(confirm.Locator("input[name='confirm']")).ToBeVisibleAsync();
                await Expect(confirm.Locator("button[type='submit']")).ToBeVisibleAsync();
                await SaveAsync(page, "admin-data-reset-confirm", width, language);
                Assert.False(await HasSidewaysScrollAsync(page));

                await journey.GotoAsync("/admin/keys");
                var key = page.Locator("li[data-key-id] details.kc-confirm").First;
                await key.Locator("summary").ClickAsync();
                await Expect(key.Locator("button[type='submit']")).ToBeVisibleAsync();
                await SaveAsync(page, "admin-keys-confirm", width, language);
                Assert.False(await HasSidewaysScrollAsync(page));
            }
        );

    private static Task<bool> HasSidewaysScrollAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1");

    private static async Task SaveAsync(IPage page, string name, int width, string language)
    {
        if (Environment.GetEnvironmentVariable("SCREENSHOTS_DIR") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"{name}-{width}-{language}.png"), FullPage = true });
    }
}
