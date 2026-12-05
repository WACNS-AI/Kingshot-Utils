using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The top navigation tabs that hold several pages, and the account button, open native popovers. A visitor opens one with
/// the mouse or the keyboard, reaches its links with Tab, and closes it with Escape, a click elsewhere or by tabbing away;
/// opening a second menu closes the first. Each menu opens under its button, on the button's start edge for a tab and its
/// end edge for the account menu, in English and Arabic. At 1024px the header still holds everything on one row.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class MenusJourney(JourneySite site, Browser browser)
{
    private static Task<bool> IsOpenAsync(ILocator popover) => popover.EvaluateAsync<bool>("p => p.matches(':popover-open')");

    [JourneyTheory]
    [InlineData(JourneyPage.DesktopWidth, "en")]
    [InlineData(JourneyPage.DesktopWidth, "ar")]
    [InlineData(JourneyPage.TabletWidth, "en")]
    [InlineData(JourneyPage.TabletWidth, "ar")]
    public Task Top_navigation_menu_opens_and_closes_with_mouse_and_keyboard(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(MenusJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/");

                var scoutButton = page.Locator(".k-topnav button[data-tab='scout']");
                var scout = page.Locator("#nav-pop-scout");
                var moreButton = page.Locator(".k-topnav button[data-tab='more']");
                var more = page.Locator("#nav-pop-more");
                var scoutLinks = scout.Locator("a.k-pop-link");

                // Mouse: a click opens the menu and shows its links; a click elsewhere closes it.
                await scoutButton.ClickAsync();
                Assert.True(await IsOpenAsync(scout), "Scout menu should be open after a click");
                await Expect(scoutButton).ToHaveAttributeAsync("aria-expanded", "true");
                await Expect(scoutLinks.First).ToBeVisibleAsync();
                await page.Mouse.ClickAsync(2, 400); // the empty margin beside the page
                Assert.False(await IsOpenAsync(scout), "a click outside should close the Scout menu");
                await Expect(scoutButton).ToHaveAttributeAsync("aria-expanded", "false");
                await Expect(scoutLinks.First).Not.ToBeVisibleAsync();

                // Keyboard: Enter opens it, Tab reaches its first link, Escape closes it and gives the focus back to the button.
                await scoutButton.FocusAsync();
                await page.Keyboard.PressAsync("Enter");
                Assert.True(await IsOpenAsync(scout), "Enter should open the Scout menu");
                await page.Keyboard.PressAsync("Tab");
                await Expect(scoutLinks.First).ToBeFocusedAsync();
                await page.Keyboard.PressAsync("Escape");
                Assert.False(await IsOpenAsync(scout), "Escape should close the Scout menu");
                await Expect(scoutButton).ToBeFocusedAsync();

                // Space opens it too; tabbing past its last link closes it.
                await page.Keyboard.PressAsync("Space");
                Assert.True(await IsOpenAsync(scout), "Space should open the Scout menu");
                var count = await scoutLinks.CountAsync();
                for (var i = 0; i < count; i++)
                    await page.Keyboard.PressAsync("Tab");
                await Expect(scoutLinks.Last).ToBeFocusedAsync();
                await page.Keyboard.PressAsync("Tab");
                Assert.False(await IsOpenAsync(scout), "tabbing out of the Scout menu should close it");

                // One menu at a time: opening More closes Scout.
                await scoutButton.ClickAsync();
                await moreButton.ClickAsync();
                Assert.True(await IsOpenAsync(more), "More menu should be open");
                Assert.False(await IsOpenAsync(scout), "opening More should close Scout");

                // The open menu sits under its button, on the button's start edge, in both directions.
                var button = await moreButton.BoundingBoxAsync();
                var menu = await more.BoundingBoxAsync();
                Assert.NotNull(button);
                Assert.NotNull(menu);
                Assert.True(
                    menu!.Y >= button!.Y + button.Height - 1 && menu.Y <= button.Y + button.Height + 12,
                    $"menu top {menu.Y} should be just under the button ({button.Y + button.Height})"
                );
                if (language == "ar")
                    Assert.True(
                        Math.Abs((menu.X + menu.Width) - (button.X + button.Width)) < 2,
                        "menu should line up with the button's right edge"
                    );
                else
                    Assert.True(Math.Abs(menu.X - button.X) < 2, "menu should line up with the button's left edge");

                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [InlineData("en")]
    [InlineData("ar")]
    public Task Header_holds_every_tool_on_one_row_at_1024px(string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            JourneyPage.TabletWidth,
            language,
            nameof(MenusJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/");
                await SignInJourney.SignInAsSeededUserAsync(journey);
                await journey.GotoAsync("/");

                await Expect(page.Locator("nav.k-topnav")).ToBeVisibleAsync();
                await Expect(page.Locator("nav.k-tabbar")).ToBeHiddenAsync();
                await Expect(page.Locator(".k-kchip")).ToBeVisibleAsync();
                await Expect(page.Locator("#lang-select")).ToBeVisibleAsync();
                await Expect(page.Locator(".k-acct-btn")).ToBeVisibleAsync();

                // One row: the bar is no taller than the header, and the navigation ends before the tools begin.
                var bar = await page.Locator(".k-topbar-in").BoundingBoxAsync();
                Assert.True(bar!.Height <= 64, $"header bar is {bar.Height}px tall: it wrapped");
                var nav = await page.Locator("nav.k-topnav").BoundingBoxAsync();
                var tools = await page.Locator(".k-topbar-tools").BoundingBoxAsync();
                var navEnd = language == "ar" ? nav!.X : nav!.X + nav.Width;
                var toolsStart = language == "ar" ? tools!.X + tools.Width : tools!.X;
                Assert.True(
                    language == "ar" ? navEnd >= toolsStart : navEnd <= toolsStart,
                    $"navigation ({navEnd}) runs into the tools ({toolsStart})"
                );
                var overflow = await page.Locator("nav.k-topnav").EvaluateAsync<bool>("n => n.scrollWidth > n.clientWidth + 1");
                Assert.False(overflow, "the tabs overflow the navigation");

                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [InlineData("en")]
    [InlineData("ar")]
    public Task Account_menu_opens_and_closes_with_mouse_and_keyboard(string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            JourneyPage.PhoneWidth,
            language,
            nameof(MenusJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/");
                await SignInJourney.SignInAsSeededUserAsync(journey);
                await journey.GotoAsync("/");

                var button = page.Locator("button.k-acct-btn");
                var account = page.Locator("#acct-pop");
                var signOut = account.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign out", "تسجيل الخروج"), Exact = true });

                await button.ClickAsync();
                Assert.True(await IsOpenAsync(account), "account menu should be open after a click");
                await Expect(signOut).ToBeVisibleAsync();
                // The menu stays on screen on a phone, whichever way the page reads, and hangs under the button.
                var viewport = page.ViewportSize!;
                var box = await account.BoundingBoxAsync();
                var anchor = await button.BoundingBoxAsync();
                Assert.NotNull(box);
                Assert.True(
                    box!.X >= 0 && box.X + box.Width <= viewport.Width,
                    $"menu {box.X}..{box.X + box.Width} is outside the {viewport.Width}px screen"
                );
                Assert.True(
                    box.Y >= anchor!.Y + anchor.Height - 1,
                    $"menu top {box.Y} should be under the button ({anchor.Y + anchor.Height})"
                );

                await page.Keyboard.PressAsync("Escape");
                Assert.False(await IsOpenAsync(account), "Escape should close the account menu");
                await Expect(button).ToBeFocusedAsync();

                await page.Keyboard.PressAsync("Enter");
                Assert.True(await IsOpenAsync(account), "Enter should open the account menu");
                await page.Mouse.ClickAsync(2, 400); // the empty margin beside the page
                Assert.False(await IsOpenAsync(account), "a click outside should close the account menu");

                await journey.AssertCleanAsync();
            }
        );
}
