using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The top navigation tabs that hold several pages, and the account button, are native details/summary menus. A visitor opens
/// one with the mouse or the keyboard, reaches its links with Tab, and closes it with Escape, a click elsewhere or by tabbing
/// away; opening a second menu closes the first. English and Arabic.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class MenusJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [InlineData("en")]
    [InlineData("ar")]
    public Task Top_navigation_menu_opens_and_closes_with_mouse_and_keyboard(string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, JourneyPage.DesktopWidth, language, nameof(MenusJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/");

            var scout = page.Locator("details.topnav-item:has(> summary[data-tab='scout'])");
            var more = page.Locator("details.topnav-item:has(> summary[data-tab='more'])");
            var scoutButton = scout.Locator("> summary");
            var scoutLinks = scout.Locator("a.dropdown-item");

            // Mouse: a click opens the menu and shows its links; a click elsewhere closes it.
            await scoutButton.ClickAsync();
            await Expect(scout).ToHaveAttributeAsync("open", "");
            await Expect(scoutLinks.First).ToBeVisibleAsync();
            await page.Mouse.ClickAsync(2, 400); // the empty margin beside the page
            await Expect(scout).Not.ToHaveAttributeAsync("open", "");
            await Expect(scoutLinks.First).Not.ToBeVisibleAsync();

            // Keyboard: Enter opens it, Escape closes it and gives the focus back to the button.
            await scoutButton.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Expect(scout).ToHaveAttributeAsync("open", "");
            await page.Keyboard.PressAsync("Tab");
            await Expect(scoutLinks.First).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await Expect(scout).Not.ToHaveAttributeAsync("open", "");
            await Expect(scoutButton).ToBeFocusedAsync();

            // Space opens it too; tabbing past its last link closes it.
            await page.Keyboard.PressAsync("Space");
            await Expect(scout).ToHaveAttributeAsync("open", "");
            var count = await scoutLinks.CountAsync();
            for (var i = 0; i < count; i++)
                await page.Keyboard.PressAsync("Tab");
            await Expect(scoutLinks.Last).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Tab");
            await Expect(scout).Not.ToHaveAttributeAsync("open", "");

            // One menu at a time: opening More closes Scout.
            await scoutButton.ClickAsync();
            await Expect(scout).ToHaveAttributeAsync("open", "");
            await more.Locator("> summary").ClickAsync();
            await Expect(more).ToHaveAttributeAsync("open", "");
            await Expect(scout).Not.ToHaveAttributeAsync("open", "");

            // The open menu opens on the start edge of its button in both directions.
            var button = await more.Locator("> summary").BoundingBoxAsync();
            var menu = await more.Locator("> ul.dropdown-menu").BoundingBoxAsync();
            Assert.NotNull(button);
            Assert.NotNull(menu);
            if (language == "ar")
                Assert.True(Math.Abs((menu!.X + menu.Width) - (button!.X + button.Width)) < 2, "menu should line up with the button's right edge");
            else
                Assert.True(Math.Abs(menu!.X - button!.X) < 2, "menu should line up with the button's left edge");

            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [InlineData("en")]
    [InlineData("ar")]
    public Task Account_menu_opens_and_closes_with_mouse_and_keyboard(string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, JourneyPage.PhoneWidth, language, nameof(MenusJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/");
            await SignInJourney.SignInAsSeededUserAsync(journey);
            await journey.GotoAsync("/");

            var account = page.Locator("details[data-account-menu]");
            var button = account.Locator("> summary");
            var signOut = account.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign out", "تسجيل الخروج"), Exact = true });

            await button.ClickAsync();
            await Expect(account).ToHaveAttributeAsync("open", "");
            await Expect(signOut).ToBeVisibleAsync();
            // The menu stays on screen on a phone, whichever way the page reads.
            var viewport = page.ViewportSize!;
            var box = await account.Locator("> ul.dropdown-menu").BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(box!.X >= 0 && box.X + box.Width <= viewport.Width, $"menu {box.X}..{box.X + box.Width} is outside the {viewport.Width}px screen");

            await page.Keyboard.PressAsync("Escape");
            await Expect(account).Not.ToHaveAttributeAsync("open", "");
            await Expect(button).ToBeFocusedAsync();

            await page.Keyboard.PressAsync("Enter");
            await Expect(account).ToHaveAttributeAsync("open", "");
            await page.Mouse.ClickAsync(2, 400); // the empty margin beside the page
            await Expect(account).Not.ToHaveAttributeAsync("open", "");

            await journey.AssertCleanAsync();
        });
}
