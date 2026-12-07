using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The top navigation tabs that hold several pages, and the language button, open native popovers. A visitor opens one with
/// the mouse or the keyboard, reaches its links with Tab, and closes it with Escape, a click elsewhere or by tabbing away;
/// opening a second menu closes the first. Each menu opens under its button, on the button's start edge for a tab and its
/// end edge for the language list, in English and Arabic. The Me menu is a sheet. At 1024px the header still holds everything
/// on one row.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class MenusJourney(JourneySite site, Browser browser)
{
    private static Task<bool> IsDialogOpenAsync(ILocator dialog) => dialog.EvaluateAsync<bool>("d => d.open");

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
                var moreButton = page.Locator(".k-topnav button[data-tab='alliance']");
                var more = page.Locator("#nav-pop-alliance");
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

                // One menu at a time: opening Alliance closes Scout.
                await scoutButton.ClickAsync();
                await moreButton.ClickAsync();
                Assert.True(await IsOpenAsync(more), "Alliance menu should be open");
                Assert.False(await IsOpenAsync(scout), "opening More should close Scout");

                // The open menu sits under its button, on the button's start edge, in both directions. core.js places it from the
                // popover's toggle event, which comes a task after the menu opens: measure once it has (data-placed), not before.
                await Expect(more).ToHaveAttributeAsync("data-placed", "");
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
                await Expect(page.Locator("button.k-langbtn[popovertarget]")).ToBeVisibleAsync();
                await Expect(page.Locator("select")).ToHaveCountAsync(0);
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
    [InlineData(JourneyPage.PhoneWidth, "en")]
    [InlineData(JourneyPage.PhoneWidth, "ar")]
    [InlineData(JourneyPage.DesktopWidth, "en")]
    [InlineData(JourneyPage.DesktopWidth, "ar")]
    public Task Me_menu_is_a_sheet_that_opens_and_closes_with_mouse_and_keyboard(int width, string language) =>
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
                await SignInJourney.SignInAsSeededUserAsync(journey);
                await journey.GotoAsync("/");

                var button = page.Locator("a[data-me-button]");
                var me = page.Locator("#me-sheet");
                var signOut = me.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign out", "تسجيل الخروج"), Exact = true });

                await button.ClickAsync();
                Assert.True(await IsDialogOpenAsync(me), "the Me sheet should be open after a click");
                await Expect(signOut).ToBeVisibleAsync();
                await Expect(me.Locator("[data-nav='me.account']")).ToBeVisibleAsync();
                await Expect(me.Locator("[data-nav='me.appearance']")).ToBeVisibleAsync();
                // The sheet stays on screen, whichever way the page reads.
                var viewport = page.ViewportSize!;
                var box = await me.BoundingBoxAsync();
                Assert.NotNull(box);
                Assert.True(
                    box!.X >= 0 && box.X + box.Width <= viewport.Width,
                    $"sheet {box.X}..{box.X + box.Width} is outside the {viewport.Width}px screen"
                );
                if (width >= JourneyPage.TabletWidth)
                {
                    var anchor = await button.BoundingBoxAsync();
                    Assert.True(
                        box.Y >= anchor!.Y + anchor.Height - 1,
                        $"the panel top {box.Y} should hang under the Me button ({anchor.Y + anchor.Height})"
                    );
                }

                await page.Keyboard.PressAsync("Escape");
                Assert.False(await IsDialogOpenAsync(me), "Escape should close the Me sheet");
                await Expect(button).ToBeFocusedAsync();

                await page.Keyboard.PressAsync("Enter");
                Assert.True(await IsDialogOpenAsync(me), "Enter should open the Me sheet");
                await page.Mouse.ClickAsync(2, 2); // outside the sheet
                Assert.False(await IsDialogOpenAsync(me), "a click outside should close the Me sheet");

                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [InlineData(JourneyPage.PhoneWidth, "en")]
    [InlineData(JourneyPage.PhoneWidth, "ar")]
    [InlineData(JourneyPage.DesktopWidth, "en")]
    public Task Language_button_lists_each_language_and_switches(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(MenusJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/privacy");

                var button = page.Locator("button.k-langbtn[popovertarget]");
                var list = page.Locator("#lang-pop");
                await button.ClickAsync();
                Assert.True(await IsOpenAsync(list), "the language list should open");
                await Expect(list).ToHaveAttributeAsync("data-placed", ""); // placed under its button (core.js, on toggle)
                var viewport = page.ViewportSize!;
                var box = await list.BoundingBoxAsync();
                Assert.True(box!.X >= 0 && box.X + box.Width <= viewport.Width, "the language list stays on screen");
                await Expect(list.Locator("button[value='en']")).ToHaveTextAsync("English");
                await Expect(list.Locator("button[value='ar']")).ToHaveTextAsync("العربية");
                await page.Keyboard.PressAsync("Escape");
                Assert.False(await IsOpenAsync(list), "Escape should close the language list");

                await journey.SwitchLanguageAsync(language == "ar" ? "en" : "ar");
                await journey.AssertCleanAsync();
            }
        );
}
