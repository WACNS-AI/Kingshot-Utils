using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens the style guide and uses the components the way a visitor would: sorts the table by a column (the sort
/// script on <c>kc-table</c>), opens a confirm, flips a switch. On a phone the table's rows are cards; nothing scrolls sideways.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ComponentsJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_sorts_the_table_opens_a_confirm_and_flips_a_switch(int width, string language) =>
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
                await page.GetByLabel(journey.Pick("Password", "كلمة المرور"), new() { Exact = true })
                    .FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));

                await journey.GotoAsync("/admin/style");
                await Expect(page.Locator("h1")).ToHaveTextAsync(journey.Pick("Style guide", "دليل الأسلوب"));

                // The copy in the page's own language comes first.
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

                // The confirm asks before it acts.
                var confirm = page.Locator("section[data-sg='confirm']").First;
                await confirm.Locator("summary", new() { HasText = journey.Pick("Remove alliance", "إزالة التحالف") }).ClickAsync();
                await Expect(confirm.Locator(".kc-confirm--danger")).ToHaveAttributeAsync("open", "");
                await Expect(confirm.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Yes, remove", "نعم، أزِله"), Exact = true }))
                    .ToBeVisibleAsync();
                // Escape backs out, and the focus goes back to the confirm's own button.
                await page.Keyboard.PressAsync("Escape");
                await Expect(confirm.Locator(".kc-confirm--danger")).Not.ToHaveAttributeAsync("open", "");
                await Expect(confirm.Locator(".kc-confirm--danger > summary")).ToBeFocusedAsync();

                // The whole row of a switch is its target: pressing the label turns it off.
                var check = page.Locator("section[data-sg='check']").First;
                var publicRoster = check.GetByRole(
                    AriaRole.Switch,
                    new() { Name = journey.Pick("Public roster", "قائمة الأعضاء علنية"), Exact = true }
                );
                await Expect(publicRoster).ToBeCheckedAsync();
                await check.GetByText(journey.Pick("Public roster", "قائمة الأعضاء علنية"), new() { Exact = true }).ClickAsync();
                await Expect(publicRoster).Not.ToBeCheckedAsync();

                await journey.AssertCleanAsync();
            }
        );
}
