using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor signs in, opens the account page and sees their name; then signs out and the header offers sign-in again. The
/// sign-in itself goes through the test sign-in endpoint, because the provider's own sign-in page cannot be reached in tests.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class SignInJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Signed_in_visitor_sees_their_account_and_signs_out(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(SignInJourney), async journey =>
        {
            var page = journey.Page;

            // The site's sign-in switch is off in the test site; this journey turns Google on and off again, so the others
            // keep the guest header they expect.
            var providers = site.Seeded.Factory.Services.GetRequiredService<AuthProviderStore>();
            await providers.SaveAsync(AuthProviders.Google, "seeded-client", "seeded-secret");
            Assert.True(await providers.SetEnabledAsync(AuthProviders.Google, true));
            try
            {
                await journey.GotoAsync("/");
                await SignInAsSeededUserAsync(journey);

                await journey.GotoAsync("/account");
                await Expect(page.GetByRole(AriaRole.Heading, new() { Name = SeededSite.UserName, Exact = true, Level = 1 })).ToBeVisibleAsync();

                // The Me button opens the Me sheet; it is a picture, so it is found by its label.
                await page.GetByRole(AriaRole.Link, new() { Name = journey.Pick($"Account menu: {SeededSite.UserName}", $"قائمة الحساب: {SeededSite.UserName}"), Exact = false } /* the label ends ", New" while a changelog entry is unseen (S3-d) */)
                    .ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign out", "تسجيل الخروج"), Exact = true }).ClickAsync();

                // Signed out, the Sign in row is the first of the Me sheet.
                await page.Locator("a[data-me-button]").ClickAsync();
                await Expect(page.GetByRole(AriaRole.Link, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true })).ToBeVisibleAsync();
                await journey.CheckPageAsync();
                await journey.AssertCleanAsync();
            }
            finally
            {
                await providers.SetEnabledAsync(AuthProviders.Google, false);
            }
        });

    /// <summary>Signs the browser in as the seeded user through the test endpoint, then makes the cookie usable on every page.</summary>
    internal static async Task SignInAsSeededUserAsync(JourneyPage journey)
    {
        var identity = SeededSite.UserIdentity;
        var form = $"provider={Uri.EscapeDataString(identity.Provider)}&key={Uri.EscapeDataString(identity.ProviderKey)}"
            + $"&name={Uri.EscapeDataString(SeededSite.UserName)}&email={Uri.EscapeDataString(identity.Email!)}&verified=true";
        var response = await journey.Page.Context.APIRequest.PostAsync(
            journey.BaseUrl + "/__test/signin",
            new APIRequestContextOptions
            {
                Headers = new Dictionary<string, string> { ["Content-Type"] = "application/x-www-form-urlencoded" },
                DataString = form,
            }
        );
        Assert.True(response.Ok, $"The test sign-in endpoint answered {response.Status}.");

        // The test endpoint sits under its own path, so the browser stores its cookie for that path only. The site needs the
        // cookie on every page, so the same cookie is set again for the root.
        var issued = (await journey.Page.Context.CookiesAsync()).Single(c => c.Name == UserSession.UserCookie);
        await journey.Page.Context.AddCookiesAsync(
            [new Cookie { Name = issued.Name, Value = issued.Value, Url = journey.BaseUrl, HttpOnly = true }]
        );
    }
}
