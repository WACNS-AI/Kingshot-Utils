using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The v2 page shell, read on the owner-only style guide (the one page that uses it so far): a floating tab bar on a phone, the
/// top bar from 1024px, and on a phone the More sheet opens, Escape closes it and the focus goes back to the More tab. Run at the
/// phone and desktop widths in English and Arabic. Set <c>KS_SHELL_SHOTS</c> to a folder to also keep a screenshot of each layout.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class V2ShellJourneys(JourneySite site, Browser browser)
{
    private static Task<bool> IsOpenAsync(ILocator details) => details.EvaluateAsync<bool>("d => d.open");

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Shell_shows_the_right_bar_and_the_more_sheet_opens_and_closes(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(V2ShellJourneys),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/admin/login");
                await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
                await journey.GotoAsync("/admin/style");

                var topbar = page.Locator("header.k-topbar");
                var topnav = page.Locator("nav.k-topnav");
                var tabbar = page.Locator("nav.k-tabbar");
                await Expect(topbar).ToBeVisibleAsync();
                await Expect(page.Locator("main#main.k-page")).ToBeVisibleAsync();
                await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "auto");

                if (width >= JourneyPage.TabletWidth)
                {
                    await Expect(topnav).ToBeVisibleAsync();
                    await Expect(tabbar).Not.ToBeVisibleAsync();
                    // A destination with several pages opens a native menu; Escape closes it and the button keeps the focus.
                    var scoutButton = topnav.Locator("button[data-tab='scout']");
                    await scoutButton.ClickAsync();
                    await Expect(page.Locator("#nav-pop-scout")).ToBeVisibleAsync();
                    await page.Keyboard.PressAsync("Escape");
                    await Expect(page.Locator("#nav-pop-scout")).Not.ToBeVisibleAsync();
                    await Expect(scoutButton).ToBeFocusedAsync();
                }
                else
                {
                    await Expect(tabbar).ToBeVisibleAsync();
                    await Expect(topnav).Not.ToBeVisibleAsync();
                    // The bar floats above the page: clear of the bottom edge, inside both side edges.
                    var box = await tabbar.BoundingBoxAsync();
                    Assert.NotNull(box);
                    Assert.True(box.Y + box.Height < 844 - 4, "the tab bar floats clear of the bottom edge");
                    Assert.True(box.X > 0 && box.X + box.Width < width, "the tab bar floats inside both side edges");
                    Assert.Equal(5, await tabbar.Locator(".k-tab").CountAsync());

                    var more = page.Locator("#more-sheet");
                    var summary = page.Locator("button[data-k-sheet='more-sheet']");
                    var sheet = more;
                    await summary.ClickAsync();
                    Assert.True(await IsOpenAsync(more), "More should open");
                    await Expect(sheet).ToBeVisibleAsync();
                    // Focus moves into the sheet.
                    await Expect(sheet.Locator("a, button").First).ToBeFocusedAsync();
                    var sheetBox = await sheet.BoundingBoxAsync();
                    Assert.NotNull(sheetBox);
                    Assert.True(sheetBox.X >= 0 && sheetBox.X + sheetBox.Width <= width, "the sheet stays inside the screen");

                    SaveShot(page, journey, width, language, "sheet");
                    await page.Keyboard.PressAsync("Escape");
                    Assert.False(await IsOpenAsync(more), "Escape should close the More sheet");
                    await Expect(summary).ToBeFocusedAsync();

                    // A tap on the page behind the sheet closes it too.
                    await summary.ClickAsync();
                    Assert.True(await IsOpenAsync(more), "More should open again");
                    await page.Mouse.ClickAsync(width / 2, 30);
                    Assert.False(await IsOpenAsync(more), "a tap outside should close the More sheet");
                }

                SaveShot(page, journey, width, language, "page");
                await journey.AssertCleanAsync();
            }
        );

    /// <summary>Keeps a screenshot of the layout when <c>KS_SHELL_SHOTS</c> names a folder; otherwise does nothing.</summary>
    private static void SaveShot(IPage page, JourneyPage journey, int width, string language, string what)
    {
        var folder = Environment.GetEnvironmentVariable("KS_SHELL_SHOTS");
        if (string.IsNullOrWhiteSpace(folder))
            return;
        Directory.CreateDirectory(folder);
        var device = width >= JourneyPage.TabletWidth ? "desktop" : "phone";
        page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(folder, $"shell-{device}-{language}-{what}.png") })
            .GetAwaiter()
            .GetResult();
    }
}
