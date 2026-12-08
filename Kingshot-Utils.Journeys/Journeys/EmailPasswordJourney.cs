using System.Text.RegularExpressions;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The owner creates an account in Admin, Users and is shown a one-time link; the link is opened and a password set (which signs
/// the person in); they sign out and sign in again with the email and the password. Email sign-in is off by default, so the
/// journey switches it on for the run and off again.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class EmailPasswordJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_creates_an_account_the_link_sets_a_password_and_the_person_signs_in_with_it(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(EmailPasswordJourney),
            async journey =>
            {
                var page = journey.Page;
                var settings = site.Seeded.Factory.Services.GetRequiredService<ISiteSettingsService>();
                await settings.SaveAsync((await settings.GetAsync()) with { PasswordSigninEnabled = true });
                try
                {
                    var suffix = Guid.NewGuid().ToString("N")[..8];
                    var name = language == "ar" ? "حساب تجريبي " + suffix : "Claude Test " + suffix;
                    var email = $"claude-{suffix}@example.test";
                    var password = "Pw-" + Guid.NewGuid().ToString("N");

                    // The owner signs in with the admin password and creates the account.
                    await journey.GotoAsync("/admin/login");
                    await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
                    await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true })
                        .ClickAsync();
                    await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
                    await journey.GotoAsync("/admin/users");

                    var create = page.Locator("[data-create-account]");
                    await create.Locator("input[name=displayName]").FillAsync(name);
                    await create.Locator("input[name=email]").FillAsync(email);
                    await create
                        .GetByRole(
                            AriaRole.Button,
                            new() { Name = journey.Pick("Create account and get link", "إنشاء الحساب والحصول على الرابط"), Exact = true }
                        )
                        .ClickAsync();

                    // The one-time link is on the answer to the form itself.
                    var link = page.Locator("[data-password-link]");
                    await Expect(link).ToBeVisibleAsync();
                    var url = await link.InputValueAsync();
                    Assert.Matches("/account/set-password/[A-Za-z0-9_-]{43}$", url);
                    await journey.CheckPageAsync();

                    // Opening it (as the person would) shows the form; a short password is refused and keeps the link.
                    await journey.GotoAsync(new Uri(url).PathAndQuery);
                    await Expect(page.Locator("[data-set-password-email]")).ToHaveTextAsync(email);
                    var form = page.Locator("[data-set-password-form]");
                    await form.Locator("input[name=password]").FillAsync("short");
                    await form.Locator("input[name=confirmPassword]").FillAsync("short");
                    await form.EvaluateAsync("f => f.noValidate = true"); // the server's refusal, not the browser's, is what is checked here
                    await form.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Save password", "حفظ كلمة المرور"), Exact = true })
                        .ClickAsync();
                    await Expect(page.Locator("[data-set-password-error='weak.TooShort']")).ToBeVisibleAsync();

                    await form.Locator("input[name=password]").FillAsync(password);
                    await form.Locator("input[name=confirmPassword]").FillAsync(password);
                    await form.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Save password", "حفظ كلمة المرور"), Exact = true })
                        .ClickAsync();

                    // Saving signs the person in: the account page shows them and their email sign-in.
                    await Expect(page).ToHaveURLAsync(new Regex("/account"));
                    await Expect(
                            page.GetByRole(
                                AriaRole.Heading,
                                new()
                                {
                                    Name = name,
                                    Exact = true,
                                    Level = 1,
                                }
                            )
                        )
                        .ToBeVisibleAsync();
                    await Expect(page.Locator("[data-account-password-email]")).ToHaveTextAsync(email);
                    await Expect(page.Locator("[data-account-done='passwordset']")).ToBeVisibleAsync();
                    await journey.CheckPageAsync();

                    // Sign out (the Me button, named after the person, opens the Me sheet), then sign in with the email and the password.
                    await page.GetByRole(
                            AriaRole.Link,
                            new() { Name = journey.Pick($"Account menu: {name}", $"قائمة الحساب: {name}"), Exact = false } /* the label ends ", New" while a changelog entry is unseen (S3-d) */
                        )
                        .ClickAsync();
                    await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign out", "تسجيل الخروج"), Exact = true })
                        .ClickAsync();
                    await Expect(page).ToHaveURLAsync(site.BaseUrl + "/"); // signed out: the header offers no sign-in link while no provider is on, the sign-in page is the way back

                    await journey.GotoAsync("/signin");
                    var signIn = page.Locator("[data-password-form]");
                    await signIn.Locator("input[name=email]").FillAsync(email);
                    await signIn.Locator("input[name=password]").FillAsync(password + "x");
                    await signIn
                        .GetByRole(
                            AriaRole.Button,
                            new() { Name = journey.Pick("Sign in with email", "تسجيل الدخول بالبريد"), Exact = true }
                        )
                        .ClickAsync();
                    await Expect(page.Locator("[data-password-error='invalid']")).ToBeVisibleAsync();
                    await journey.CheckPageAsync();

                    await signIn.Locator("input[name=password]").FillAsync(password);
                    await signIn
                        .GetByRole(
                            AriaRole.Button,
                            new() { Name = journey.Pick("Sign in with email", "تسجيل الدخول بالبريد"), Exact = true }
                        )
                        .ClickAsync();
                    await journey.GotoAsync("/account");
                    await Expect(
                            page.GetByRole(
                                AriaRole.Heading,
                                new()
                                {
                                    Name = name,
                                    Exact = true,
                                    Level = 1,
                                }
                            )
                        )
                        .ToBeVisibleAsync();
                    await journey.AssertCleanAsync();
                }
                finally
                {
                    await settings.SaveAsync((await settings.GetAsync()) with { PasswordSigninEnabled = false });
                }
            }
        );
}
