using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner signs in through the real form, sees the overview, then opens one page from each admin section. Each page shows its
/// own title and the owner's menu.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class AdminJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_signs_in_and_opens_a_page_from_each_admin_section(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(AdminJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/admin/login");

            await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
            await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();

            await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
            await journey.CheckPageAsync();
            await ExpectOwnerPageAsync(journey, journey.Pick("Overview", "نظرة عامة"));

            // One page from each category of the owner's menu: events, gift codes, members, data sources, site.
            await journey.GotoAsync("/admin/events");
            await ExpectOwnerPageAsync(journey, journey.Pick("Events", "الفعاليات"));
            await journey.GotoAsync("/admin/gift-codes");
            await ExpectOwnerPageAsync(journey, journey.Pick("Gift codes", "رموز الهدايا"));
            await journey.GotoAsync("/admin/users");
            await ExpectOwnerPageAsync(journey, journey.Pick("Users", "المستخدمون"));
            await journey.GotoAsync("/admin/keys");
            await ExpectOwnerPageAsync(journey, journey.Pick("API keys", "مفاتيح API"));
            await journey.GotoAsync("/admin/settings");
            await ExpectOwnerPageAsync(journey, journey.Pick("Settings", "الإعدادات"));

            await journey.AssertCleanAsync();
        });

    /// <summary>
    /// The page's title is the section's name, and the owner's menu is visible. On a phone the menu sits in a closed sheet, so
    /// the sheet is opened first, as a visitor would open it.
    /// </summary>
    private static async Task ExpectOwnerPageAsync(JourneyPage journey, string title)
    {
        var page = journey.Page;
        // The page says which section it is, and the owner menu marks it as the open page.
        await Expect(page.Locator("main h1").First).ToContainTextAsync(title);
        Assert.True(await page.Locator("nav.k-adm-nav a[aria-current='page']").CountAsync() > 0, $"the owner menu does not mark {title} as the open page");
        if (journey.Width == JourneyPage.PhoneWidth)
            await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Owner menu", "قائمة المالك"), Exact = true }).ClickAsync();
        await Expect(page.Locator("nav.k-adm-nav").Filter(new LocatorFilterOptions { Visible = true }).First).ToBeVisibleAsync();
    }
}
