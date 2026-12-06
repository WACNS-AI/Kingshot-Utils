using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner opens Admin, Users, starts a read-only "View as this user" for the seeded player (re-entering the admin password),
/// sees the bar on the player's pages (name, mode, time left, Stop), meets the read-only refusal when a form is saved, and stops.
/// The refusal is a 403 page, which the browser logs as a console error, so the journey checks it last and does not end with
/// <see cref="JourneyPage.AssertCleanAsync"/>; everything before it is checked.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ViewAsJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_views_as_a_user_read_only_meets_the_block_and_stops(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ViewAsJourney),
            async journey =>
            {
                var page = journey.Page;
                var userId = site.Seeded.UserId.ToString(CultureInfo.InvariantCulture);
                var name = SeededSite.UserName;

                // Sign in as the owner (the password login), then open the player's row on Admin, Users.
                await journey.GotoAsync("/admin/login");
                await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
                await journey.GotoAsync("/admin/users?q=" + Uri.EscapeDataString(name));

                var fold = page.Locator($"[data-user-row='{userId}'] [data-user-view-as]");
                await fold.Locator("summary").ClickAsync();
                await fold.Locator("input[name=password]").FillAsync(AdminSession.OwnerPassword);
                await fold.GetByRole(AriaRole.Button, new() { Name = journey.Pick("View as this user", "عرض بصفة هذا المستخدم"), Exact = true }).ClickAsync();

                // The bar is on the home page and on the account page, in the language and direction of the visit.
                var bar = page.Locator("[data-viewas='readonly']");
                await Expect(bar).ToBeVisibleAsync();
                await Expect(bar).ToContainTextAsync(name);
                await Expect(bar).ToContainTextAsync(journey.Pick("Read-only", "للقراءة فقط"));
                await Expect(bar).ToContainTextAsync(journey.Pick("ends in", "ينتهي خلال"));
                await Expect(bar.Locator("[data-viewas-stop]")).ToBeVisibleAsync();
                await journey.CheckPageAsync();

                await journey.GotoAsync("/account");
                await Expect(bar).ToBeVisibleAsync();
                await Expect(page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true, Level = 1 })).ToBeVisibleAsync();
                await journey.AssertCleanAsync();

                // The bar stays in view after scrolling (it is part of the sticky top bar) and does not push the page sideways.
                await page.EvaluateAsync("window.scrollTo(0, document.body.scrollHeight)");
                await Expect(bar).ToBeInViewportAsync();

                // Saving a form is refused in read-only mode, with the reason, and the bar is still there to stop.
                await page.Locator("#home-kingdom").FillAsync("1241");
                await page.Locator("form[action='/account/home'] button[type=submit]").First.ClickAsync();
                await Expect(page.Locator("[data-viewas-blocked='readonly']")).ToBeVisibleAsync();
                await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 }))
                    .ToContainTextAsync(journey.Pick("Read-only view: actions are off", "عرض للقراءة فقط: الإجراءات متوقفة"));
                await Expect(bar).ToBeVisibleAsync();

                // Stop returns to the admin Users page, as the owner, with no bar.
                await bar.Locator("[data-viewas-stop]").ClickAsync();
                await Expect(page).ToHaveURLAsync(new Regex("/admin/users$"));
                await Expect(page.Locator("[data-viewas]")).ToHaveCountAsync(0);
            }
        );
}
