using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// A visitor finds the seeded alliance, opens its page, then goes on to the event sign-up and sees the form. The alliance page
/// has no link to a sign-up, so the journey reaches the sign-up through the Sign-ups list, which is where the home page's
/// alliance tools send an alliance member.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class AllianceSignUpJourney(JourneySite site, Browser browser)
{
    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Alliance_page_leads_to_the_event_sign_up_form(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(AllianceSignUpJourney), async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/alliances");

            // The field's label now carries the visible "Required" mark, so it is matched by its start, not exactly.
            await page.GetByLabel(new Regex(journey.Pick("^Or find by name or tag", "^أو ابحث بالاسم أو الوسم")))
                .FillAsync(SeededSite.AllianceTag);
            await page.GetByRole(AriaRole.Option, new() { Name = SeededSite.AllianceName }).ClickAsync();

            await Expect(page).ToHaveURLAsync(new Regex($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}$"));
            await journey.CheckPageAsync();
            await Expect(page.GetByText(SeededSite.AllianceName, new() { Exact = true }).First).ToBeVisibleAsync();

            await journey.GotoAsync("/sign-ups");
            await page.Locator($"[data-signup-event='{site.Seeded.SignupCode}'] a.k-su-row__link").ClickAsync();

            await Expect(page).ToHaveURLAsync(new Regex($"/sign-ups/{site.Seeded.SignupCode}$"));
            await journey.CheckPageAsync();
            var form = page.Locator("[data-signup-form]");
            await Expect(form).ToBeVisibleAsync();
            // The label also carries the visible "Required" mark, so the name is matched as a part, not exactly.
            await Expect(form.GetByLabel(new Regex(journey.Pick("^Governor ID", "^معرّف الحاكم")))).ToBeVisibleAsync();
            await Expect(form.GetByLabel(journey.Pick("Troop type", "نوع القوات"), new() { Exact = true })).ToBeVisibleAsync();
            await Expect(form.GetByLabel(journey.Pick("Troop tier", "مستوى القوات"), new() { Exact = true })).ToBeVisibleAsync();
            await Expect(form.GetByLabel(journey.Pick("Truegold level", "مستوى الذهب الحقيقي"), new() { Exact = true })).ToBeVisibleAsync();
            await Expect(form.GetByLabel(journey.Pick("Note for the organizer (optional)", "ملاحظة للمنظّم (اختيارية)"), new() { Exact = true })).ToBeVisibleAsync();

            // The scripts the page loads for itself: the deadline counts down (k/countdown.js) and the page's address
            // copies with a press (core.js), the result spoken in the status line.
            // Every group is a number, and the countdown is alive: with the page's clock moved on by two minutes, the groups read differently.
            // A group is one cell per digit; the newest face of each cell is the digit shown (a rolling cell holds the old one too).
            const string readGroups = "vals => vals.map(v => [...v.querySelectorAll('.k-cd__d')].map(c => c.querySelector('.k-cd__s i:last-child')?.textContent ?? '').join(''))";
            var groups = page.Locator("time[data-k-countdown]").First.Locator("[data-k-cd-val]");
            await page.Clock.InstallAsync();
            await page.ReloadAsync();
            await Expect(groups.First).ToBeVisibleAsync();
            var before = await groups.EvaluateAllAsync<string[]>(readGroups);
            Assert.NotEmpty(before);
            Assert.All(before, v => Assert.Matches(@"^\d{2,}$", v));
            var spoken = page.Locator("time[data-k-countdown] [data-k-cd-sr]").First;
            var spokenBefore = await spoken.TextContentAsync();
            await page.Clock.FastForwardAsync(120_000);
            await Expect(spoken).Not.ToHaveTextAsync(spokenBefore ?? "");
            Assert.NotEqual(before, await groups.EvaluateAllAsync<string[]>(readGroups));
            await page.Locator("details.k-fold > summary").Last.ClickAsync(); // the share fold holds the address and its copy button
            var copy = page.Locator(".k-su-share button[data-copy]:visible").First;
            await copy.ClickAsync();
            await Expect(copy).ToHaveAttributeAsync("data-copied", "");
            await Expect(page.Locator("#copy-status")).Not.ToBeEmptyAsync();

            await journey.AssertCleanAsync();
        });
}
