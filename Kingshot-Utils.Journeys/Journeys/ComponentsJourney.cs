using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens the style guide and uses the components the way a visitor would: sorts the table by a column (the sort
/// script on <c>k-table</c>), flips a switch, opens a sheet. On a phone the table's rows are cards; nothing scrolls sideways.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ComponentsJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_sorts_the_table_flips_a_switch_and_opens_a_sheet(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ComponentsJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/admin/login");
                await journey.PasswordField
                    .FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));

                await journey.GotoAsync("/admin/style");
                await Expect(page.Locator("h1")).ToHaveTextAsync(journey.Pick("Style guide", "دليل الأسلوب"));

                // The first of the five theme panels (night) is enough: the others hold the same markup.
                var table = page.Locator("section[data-sg='table']").First;
                var rows = table.Locator("tbody tr");
                var power = table.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Power", "القوة"), Exact = true });

                // Numbers sort high to low first, then low to high.
                await power.ClickAsync();
                await Expect(table.Locator("th[data-sort='num']").First).ToHaveAttributeAsync("aria-sort", "descending");
                await Expect(rows.First.Locator("th")).ToHaveTextAsync(journey.Pick("Sample Lord", "حاكم تجريبي"));
                await power.ClickAsync();
                await Expect(table.Locator("th[data-sort='num']").First).ToHaveAttributeAsync("aria-sort", "ascending");
                await Expect(rows.First.Locator("th")).ToHaveTextAsync(journey.Pick("Second Sample", "عينة ثانية"));

                // Below 640px each row is a card; on a desktop it is a table row.
                var display = await rows.First.EvaluateAsync<string>("row => getComputedStyle(row).display");
                Assert.Equal(width < 640 ? "block" : "table-row", display);

                // The whole row of a switch is its target: pressing the label turns it off.
                var check = page.Locator("section[data-sg='check']").First;
                var publicRoster = check.GetByRole(
                    AriaRole.Switch,
                    new() { Name = journey.Pick("Public roster", "قائمة الأعضاء علنية"), Exact = true }
                );
                await Expect(publicRoster).ToBeCheckedAsync();
                await check.GetByText(journey.Pick("Public roster", "قائمة الأعضاء علنية"), new() { Exact = true }).ClickAsync();
                await Expect(publicRoster).Not.ToBeCheckedAsync();

                // The sheet opens as a modal dialog from its trigger and the close button closes it.
                var sheet = page.Locator("dialog#sg-night-sheet-demo");
                await page.Locator("section[data-sg='sheet']").First.Locator("[data-k-sheet]").ClickAsync();
                await Expect(sheet).ToBeVisibleAsync();
                await sheet.GetByRole(AriaRole.Link, new() { Name = journey.Pick("Close", "إغلاق") }).ClickAsync();
                await Expect(sheet).Not.ToBeVisibleAsync();

                // The trigger is a link: by keyboard, Enter opens the same modal (showModal, not the no-script :target view), Escape
                // closes it and the focus returns to the link.
                var trigger = page.Locator("section[data-sg='sheet']").First.Locator("[data-k-sheet]");
                await trigger.FocusAsync();
                await page.Keyboard.PressAsync("Enter");
                await Expect(sheet).ToBeVisibleAsync();
                Assert.True(await sheet.EvaluateAsync<bool>("d => d.matches(':modal')"), "the sheet did not open as a modal dialog");
                await page.Keyboard.PressAsync("Escape");
                await Expect(sheet).Not.ToBeVisibleAsync();
                await Expect(trigger).ToBeFocusedAsync();

                await journey.AssertCleanAsync();
            }
        );
}
