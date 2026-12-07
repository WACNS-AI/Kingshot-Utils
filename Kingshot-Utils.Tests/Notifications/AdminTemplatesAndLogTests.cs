using System.Net;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Tests.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>The owner's Templates and Send log pages.</summary>
public sealed class AdminTemplatesAndLogTests
{
    private static async Task<string> BodyAsync(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    private static Dictionary<string, string> Fields(string action, string titleEn = "", string bodyEn = "", string titleAr = "", string bodyAr = "") =>
        new()
        {
            ["action"] = action,
            ["title-en"] = titleEn,
            ["body-en"] = bodyEn,
            ["title-ar"] = titleAr,
            ["body-ar"] = bodyAr,
        };

    private static Task<IReadOnlyList<TemplateRow>> SavedAsync(Infrastructure.SiteFactory f) => f.Services.GetRequiredService<NotificationStore>().TemplatesAsync(CancellationToken.None);

    [Fact]
    public async Task The_pages_need_a_signed_in_owner_or_manager()
    {
        using var f = new Infrastructure.SiteFactory();
        var anonymous = new AdminSession(f);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/notifications/templates")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/notifications/log")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/notifications/log.csv")).StatusCode);
    }

    [Fact]
    public async Task The_templates_page_has_a_box_per_type_and_language_with_the_built_in_text_as_the_hint_and_a_sample()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await admin.GetAsync("/admin/notifications/templates"));
        foreach (var type in NotificationCatalog.All)
            Assert.Contains($"data-type=\"{type.Key}\"", html);
        Assert.Contains("name=\"title-en\"", html);
        Assert.Contains("name=\"body-ar\"", html);
        Assert.Contains("data-template-preview", html);
        Assert.Contains("New gift code", html);
        Assert.DoesNotContain("data-template-gap", html);
        Assert.DoesNotContain("data-template-modified", html);
    }

    [Fact]
    public async Task Saving_a_text_for_one_language_is_used_by_the_renderer_warns_about_the_other_and_can_be_cleared()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var post = await admin.PostFormAsync(
            "/admin/notifications/templates",
            "/admin/notifications/templates/gift.code.new",
            Fields("save", "Fresh code", "{code} is out")
        );
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        var row = Assert.Single(await SavedAsync(f));
        Assert.Equal(("gift.code.new", "en", "Fresh code", "{code} is out"), (row.TypeKey, row.Culture, row.Title, row.Body));

        var renderer = f.Services.GetRequiredService<INotificationRenderer>();
        var rendered = await renderer.RenderAsync(
            new RenderRequest(
                NotifyTypes.GiftCodeNew,
                "code:1",
                new Dictionary<string, string> { ["code"] = "KS1" },
                ["KS1"],
                1,
                "/gift-codes",
                null,
                "en",
                "UTC",
                new ChannelLimits(0, 0),
                false,
                "Kingshot Utils"
            ),
            CancellationToken.None
        );
        Assert.Equal(("Fresh code", "KS1 is out"), (rendered.Title, rendered.Body));

        var html = await BodyAsync(await admin.GetAsync("/admin/notifications/templates"));
        Assert.Contains("data-template-gap", html);
        Assert.Contains("data-template-modified", html);

        var cleared = await admin.PostFormAsync("/admin/notifications/templates", "/admin/notifications/templates/gift.code.new", Fields("reset"));
        Assert.Equal(HttpStatusCode.Redirect, cleared.StatusCode);
        Assert.Empty(await SavedAsync(f));
    }

    [Fact]
    public async Task A_preview_shows_the_typed_text_without_saving_and_a_too_long_title_saves_nothing()
    {
        using var f = new Infrastructure.SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var preview = await admin.PostFormAsync(
            "/admin/notifications/templates",
            "/admin/notifications/templates/schedule.starting",
            Fields("preview", "Get ready", "{name} begins in {n} min {oops}")
        );
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var html = await BodyAsync(preview);
        Assert.Contains("Swordland Showdown begins in 30 min", html);
        Assert.Contains("data-template-unknown", html);
        Assert.Empty(await SavedAsync(f));

        var tooLong = await admin.PostFormAsync(
            "/admin/notifications/templates",
            "/admin/notifications/templates/schedule.starting",
            Fields("save", new string('x', 121), "ok")
        );
        Assert.Equal(HttpStatusCode.OK, tooLong.StatusCode);
        Assert.Contains("data-template-error=\"title\"", await BodyAsync(tooLong));
        Assert.Empty(await SavedAsync(f));

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await admin.PostFormAsync("/admin/notifications/templates", "/admin/notifications/templates/no.such.type", Fields("save", "a", "b"))).StatusCode
        );
    }

    [Fact]
    public async Task The_send_log_lists_deliveries_filters_them_and_exports_the_filtered_rows_without_text()
    {
        using var k = new NotifyKit();
        var user = await k.UserAsync("logged");
        await k.Notifier.PublishAsync(NotifyKit.Intent(NotifyTypes.AccountVerified, "verified:log", NotifyScope.User, user.ToString(System.Globalization.CultureInfo.InvariantCulture), item: "SECRET-TEXT"));
        await k.RunAllAsync();
        var admin = await AdminSession.SignedInAsync(k.Factory);

        var all = await BodyAsync(await admin.GetAsync("/admin/notifications/log"));
        Assert.Contains("data-log-row", all);
        Assert.Contains("account.verified", all);
        Assert.Contains("data-log-export", all);
        Assert.DoesNotContain("SECRET-TEXT", all);

        var sent = await BodyAsync(await admin.GetAsync("/admin/notifications/log?status=sent&type=account.verified&channel=inapp"));
        Assert.Contains("data-log-row", sent);
        var failed = await BodyAsync(await admin.GetAsync("/admin/notifications/log?status=failed"));
        Assert.DoesNotContain("data-log-row", failed);
        Assert.Contains("data-log-empty", failed);

        var csv = await admin.GetAsync($"/admin/notifications/log.csv?user={user}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.StartsWith("text/csv", csv.Content.Headers.ContentType!.ToString());
        var text = await BodyAsync(csv);
        Assert.Contains("time_utc,type,channel,recipient,status,reason,attempts", text);
        Assert.Contains($"account.verified,inapp,{user},sent", text);
        Assert.DoesNotContain("SECRET-TEXT", text);
        var none = await BodyAsync(await admin.GetAsync("/admin/notifications/log.csv?status=failed"));
        Assert.Equal(1, none.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }
}
