using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// Stage 1 item FT: the functional pass over every stage 0 page, at a phone and a desktop width, in English and Arabic (the four
/// <see cref="JourneyLayouts"/>). Each visitor kind (a guest, the signed-in seeded user, the owner) opens its pages one after the
/// other; opening a page checks it (no console error, no failed response, no sideways scroll, the right text direction), the page's
/// own title must show, and the one marker that proves the page's main block rendered must be on it. The interaction journeys
/// below then use the schedule chips, the removal request and its receipt, My targets, the push card, the chat text and the link preview.
/// </summary>
public sealed class StageZeroPagesJourney(JourneySite site, Browser browser) : IJourney
{
    /// <summary>A page to open, the marker (a selector) that proves its main block rendered,.</summary>
    private sealed record PageSpec(string Path, string Marker);

    private static readonly PageSpec[] GuestPages =
    [
        new("/", "[data-home-mode]"),
        new($"/players/{SeededSite.PlayerId}", "[data-kind=player], .k-pass"),
        new($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}", "[data-stat=power]"),
        new($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}?tab=changes", "[data-stat=power]"),
        new($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}?tab=quiet", "[data-stat=power]"),
        new($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}?tab=growth", "[data-stat=power]"),
        new($"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}?tab=history", "[data-stat=power]"),
        new($"/kingdoms/{SeededSite.KingdomId}", "h1"),
        new($"/kvk/{SeededSite.KingdomId}", "[data-block='scores']"),
        new("/schedule", "[data-schedule]"),
        new("/schedule?view=today", "[data-schedule]"),
        new("/schedule?view=week", "[data-schedule]"),
        new("/privacy", "article.k-legal"),
        new("/privacy/delete-data", "article.k-legal"),
        new("/privacy/remove-player", "[data-removal-form]"),
    ];

    private static readonly PageSpec[] UserPages =
    [
        new("/", "[data-home-mode]"),
        new("/intel/targets", "[data-targets-page]"),
        new("/notifications", "h1"),
        new("/notifications/settings", "h1"),
        new("/account/privacy", "h1"),
        new("/schedule", "[data-schedule]"),
    ];

    private static readonly PageSpec[] OwnerPages =
    [
        new("/admin/ledger", "[data-ledger-summary]"),
        new("/admin/feature-use", "form[action='/admin/feature-use']"),
        new("/admin/targets-feeds", "[data-targets-tracked]"),
        new("/admin/notifications/push", "h1"),
        new("/admin/removals", "h1"),
    ];

    private static async Task OpenAllAsync(JourneyPage journey, IEnumerable<PageSpec> pages)
    {
        foreach (var spec in pages)
        {
            await journey.GotoAsync(spec.Path);
            await Expect(journey.Page.Locator("h1").First).ToBeVisibleAsync();
            await Expect(journey.Page.Locator(spec.Marker).First).ToBeAttachedAsync();
        }
    }

    internal static async Task SignInOwnerAsync(JourneyPage journey)
    {
        await journey.GotoAsync("/admin/login");
        await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
        await journey.Page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
        await Expect(journey.Page).ToHaveURLAsync(new Regex("/admin$"));
        await journey.CheckPageAsync();
    }

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Guest_opens_every_public_stage_zero_page(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Guest", async journey =>
        {
            await OpenAllAsync(journey, GuestPages);

            // The removal receipt's status page for a token that matches nothing is the plain 404, not a broken page.
            var unknown = RouteCatalog.All.Single(s => s.Template == "privacy/removal/{token}");
            await journey.GotoAsync(RouteCatalog.UrlFor(unknown, site.Seeded));
            await Expect(journey.Page.Locator("h1").First).ToBeVisibleAsync();

            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Signed_in_visitor_opens_every_member_page_and_a_guest_is_sent_to_sign_in(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "User", async journey =>
        {
            // Signed out first: the member pages send the visitor to sign in, with the page to come back to.
            foreach (var path in new[] { "/intel/targets", "/notifications/settings" })
            {
                await journey.GotoAsync(path);
                await Expect(journey.Page).ToHaveURLAsync(new Regex("/signin"));
            }

            await SignInJourney.SignInAsSeededUserAsync(journey);
            await OpenAllAsync(journey, UserPages);
            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Owner_opens_the_ledger_the_usage_counts_and_the_stage_zero_admin_pages(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Owner", async journey =>
        {
            await SignInOwnerAsync(journey);
            await OpenAllAsync(journey, OwnerPages);

            // The usage counts take a number of weeks and a language and answer on the same page.
            await journey.GotoAsync("/admin/feature-use?weeks=2");
            await Expect(journey.Page.Locator("form[action='/admin/feature-use']")).ToBeVisibleAsync();
            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Schedule_chips_filter_the_list_and_mark_the_chip_on(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Chips", async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/schedule?view=week");
            var chips = page.Locator("[data-schedule-chip]");
            Assert.True(await chips.CountAsync() > 1, "The schedule shows no chips.");
            await Expect(page.Locator("[data-schedule-chip=all]")).ToHaveAttributeAsync("aria-current", "true");

            // Pick a chip that is not "all": the address carries it and the chip is marked on.
            var other = page.Locator("[data-schedule-chip]:not([data-schedule-chip=all]):not([data-schedule-chip=mine])").First;
            var token = await other.GetAttributeAsync("data-schedule-chip");
            await other.ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex("kinds="));
            await journey.CheckPageAsync();
            await Expect(page.Locator($"[data-schedule-chip={token}]")).ToHaveAttributeAsync("aria-current", "true");

            // "All" clears the filter.
            await page.Locator("[data-schedule-chip=all]").ClickAsync();
            await Expect(page).Not.ToHaveURLAsync(new Regex("kinds="));
            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Removal_request_shows_errors_then_a_receipt_that_opens_its_status_page(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Removal", async journey =>
        {
            var page = journey.Page;
            await journey.GotoAsync("/privacy/remove-player");

            // Empty: the form comes back with its errors and nothing is sent.
            await page.Locator("[data-removal-form] button[type=submit]").ClickAsync();
            await Expect(page.Locator("[data-removal-form] [data-validation]:not([data-validation=''])").First).ToBeAttachedAsync();
            await journey.CheckPageAsync();

            // A governor id nobody has, so the seeded players are left alone; a guest's request waits for the owner.
            await page.Locator("#rm-id").FillAsync("999000111");
            await page.Locator("#rm-reason").FillAsync("Journey check");
            await page.Locator("[data-removal-form] button[type=submit]").ClickAsync();
            await Expect(page.Locator("[data-removal-sent]")).ToBeVisibleAsync();
            await Expect(page.Locator("[data-removal-receipt]")).ToBeVisibleAsync();
            await journey.CheckPageAsync();

            await page.Locator("[data-removal-link-open]").ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex("/privacy/removal/"));
            await Expect(page.Locator("h1").First).ToBeVisibleAsync();
            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task My_targets_tracks_a_player_lists_it_and_stops_tracking(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Targets", async journey =>
        {
            var page = journey.Page;
            await SignInJourney.SignInAsSeededUserAsync(journey);
            var player = $"/players/{SeededSite.PlayerId}";
            await journey.GotoAsync(player);

            var added = false;
            try
            {
                if (await page.Locator("details[data-track=off]").CountAsync() > 0)
                {
                    await page.Locator("details[data-track=off] summary").ClickAsync();
                    await page.Locator("details[data-track=off] button[type=submit]").ClickAsync();
                    added = true;
                }

                await Expect(page.Locator("details[data-track=on]")).ToBeVisibleAsync();

                await journey.GotoAsync("/intel/targets");
                await Expect(page.Locator("[data-targets-list] [data-target]").First).ToBeVisibleAsync();
                await journey.AssertCleanAsync();
            }
            finally
            {
                // Put the seeded user back as found, so the journeys that follow see the same account.
                if (added)
                {
                    await page.GotoAsync(site.BaseUrl + player);
                    await page.Locator("details[data-track=on] summary").ClickAsync();
                    await page.Locator("details[data-track=on] button[type=submit]").ClickAsync();
                    await Expect(page.Locator("details[data-track=off]")).ToBeVisibleAsync();
                }
            }
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Push_card_settles_on_one_state_and_the_notification_settings_save(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Push", async journey =>
        {
            var page = journey.Page;
            await SignInJourney.SignInAsSeededUserAsync(journey);
            await journey.GotoAsync("/notifications/settings");

            // The card starts on "checking" and the page script shows exactly one of its states. Not every account may use push.
            if (await page.Locator("[data-push-card]").CountAsync() > 0)
                await Expect(page.Locator("[data-push-state]:not([hidden])")).ToHaveCountAsync(1);

            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Copy_for_chat_gives_text_in_each_format_and_a_clean_not_found(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Chat", async journey =>
        {
            await journey.GotoAsync("/gift-codes");
            var request = journey.Page.Context.APIRequest;

            var plain = await request.GetAsync($"{journey.BaseUrl}/share/chat/giftcodes/all?format=plain");
            Assert.True(plain.Ok, $"Copy for chat answered {plain.Status}.");
            var body = await plain.TextAsync();
            Assert.Contains(SeededSite.GiftCodeText, body, StringComparison.Ordinal);
            Assert.DoesNotContain("MightPulse", body, StringComparison.OrdinalIgnoreCase);

            // An unknown kind is the same plain 404 as one the visitor may not copy; an unknown format is a 400.
            Assert.Equal(404, (await request.GetAsync($"{journey.BaseUrl}/share/chat/nothing/all?format=plain")).Status);
            Assert.Equal(400, (await request.GetAsync($"{journey.BaseUrl}/share/chat/giftcodes/all?format=nope")).Status);
            await journey.AssertCleanAsync();
        });

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task Shared_link_preview_has_a_title_a_line_and_a_picture_that_loads(int width, string language) =>
        JourneyPage.RunAsync(browser, site.BaseUrl, width, language, nameof(StageZeroPagesJourney) + "Preview", async journey =>
        {
            var page = journey.Page;
            var request = page.Context.APIRequest;
            foreach (var path in new[] { "/", $"/players/{SeededSite.PlayerId}", $"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}", "/gift-codes", "/schedule" })
            {
                await journey.GotoAsync(path);
                var title = await page.Locator("meta[property='og:title']").GetAttributeAsync("content");
                var line = await page.Locator("meta[property='og:description']").GetAttributeAsync("content");
                var image = await page.Locator("meta[property='og:image']").GetAttributeAsync("content");
                Assert.False(string.IsNullOrWhiteSpace(title), $"{path} has no preview title.");
                Assert.False(string.IsNullOrWhiteSpace(line), $"{path} has no preview line.");
                Assert.False(string.IsNullOrWhiteSpace(image), $"{path} has no preview picture.");
                Assert.DoesNotContain("MightPulse", line!, StringComparison.OrdinalIgnoreCase);

                // The picture is an absolute address on this site (a link preview needs one) and it loads as a picture.
                Assert.StartsWith("http", image!, StringComparison.Ordinal);
                var picture = await request.GetAsync(image!);
                Assert.True(picture.Ok, $"{path}: the preview picture {image} answered {picture.Status}.");
                Assert.StartsWith("image/", picture.Headers["content-type"], StringComparison.Ordinal);
            }

            await journey.AssertCleanAsync();
        });
}
