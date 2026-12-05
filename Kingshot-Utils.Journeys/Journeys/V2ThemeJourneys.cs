using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The theme studio on the owner-only style guide (the one v2 page so far): a visitor opens the sheet from the footer and picks
/// Day, the page changes at once and is still Day after a reload; then a signed-in visitor picks Jade, loses every cookie of the
/// browser, signs in again and still sees Jade, because the choice is kept on the account. Run at the phone and desktop widths in
/// English and Arabic.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class V2ThemeJourneys(JourneySite site, Browser browser)
{
    private static async Task OwnerSignInAsync(JourneyPage journey)
    {
        var page = journey.Page;
        await journey.GotoAsync("/admin/login");
        await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
    }

    /// <summary>Opens the sheet from the footer entry, picks the tile of <paramref name="theme"/> and waits for the save.</summary>
    private static async Task PickAsync(JourneyPage journey, string theme)
    {
        var page = journey.Page;
        await page.Locator(".k-studio-foot .k-studio-open").ClickAsync();
        var sheet = page.Locator("#studio-sheet");
        await Expect(sheet).ToBeVisibleAsync();
        await sheet.Locator($"label.k-studio-opt:has(input[value={theme}])").ClickAsync();
        // The page changes at once, before the save has answered.
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
        // The save is done when the browser holds the cookie the server set (the fetch answer itself is a redirect the page never reads).
        for (var i = 0; i < 100 && !(await page.Context.CookiesAsync()).Any(c => c.Name == "k_theme" && c.Value == theme); i++)
            await Task.Delay(100);
        Assert.Contains(await page.Context.CookiesAsync(), c => c.Name == "k_theme" && c.Value == theme);
        await page.Keyboard.PressAsync("Escape");
        await Expect(sheet).Not.ToBeVisibleAsync();
    }

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task A_chosen_theme_stays_after_a_reload_and_after_signing_in_again(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(V2ThemeJourneys),
            async journey =>
            {
                var page = journey.Page;
                var accountTouched = false;
                try
                {
                    await OwnerSignInAsync(journey);
                    await journey.GotoAsync("/admin/style");

                    // A visitor picks Day: it applies at once and survives a reload.
                    await PickAsync(journey, "day");
                    await page.ReloadAsync();
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "day");
                    await Expect(page.Locator("#studio-sheet input[value=day]")).ToBeCheckedAsync(new() { Timeout = 5000 });

                    // A signed-in visitor picks Jade: the account keeps it, so a fresh browser that signs in again gets it back.
                    await SignInJourney.SignInAsSeededUserAsync(journey);
                    accountTouched = true;
                    await journey.GotoAsync("/admin/style");
                    // The seeded account keeps its choice between runs, so step away from Jade first: picking the theme that is
                    // already ticked changes nothing.
                    await PickAsync(journey, "ember");
                    await PickAsync(journey, "jade");
                    await page.Context.ClearCookiesAsync();
                    await page.Context.AddCookiesAsync([
                        new Cookie { Name = ".AspNetCore.Culture", Value = language == "ar" ? "c%3Dar%7Cuic%3Dar" : "c%3Den%7Cuic%3Den", Url = journey.BaseUrl },
                    ]);
                    await OwnerSignInAsync(journey);
                    await journey.GotoAsync("/admin/style");
                    Assert.DoesNotContain(await page.Context.CookiesAsync(), c => c.Name == "k_theme");
                    await SignInJourney.SignInAsSeededUserAsync(journey);
                    await journey.GotoAsync("/admin/style");
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "jade");

                    // The account menu has the same entry: it closes the menu and opens the sheet.
                    await page.Locator(".k-acct-btn").ClickAsync();
                    var menu = page.Locator("#acct-pop");
                    await Expect(menu).ToBeVisibleAsync();
                    await menu.Locator("button[data-k-sheet=studio-sheet]").ClickAsync();
                    await Expect(page.Locator("#studio-sheet")).ToBeVisibleAsync();
                    await Expect(menu).Not.ToBeVisibleAsync();
                    await page.Keyboard.PressAsync("Escape");

                    await journey.AssertCleanAsync();
                }
                finally
                {
                    // The seeded account is shared with the other journeys: leave it on Automatic, not Jade.
                    if (accountTouched)
                    {
                        try
                        {
                            await SignInJourney.SignInAsSeededUserAsync(journey);
                            await journey.GotoAsync("/admin/style");
                            if (!await page.Locator("#studio-sheet input[value=auto]").IsCheckedAsync())
                                await PickAsync(journey, "auto");
                        }
                        catch (Exception)
                        {
                            // Restoring is best effort; the journey's own failure (if any) is the one to report.
                        }
                    }
                }
            }
        );
}
