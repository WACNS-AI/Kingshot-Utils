using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Models;
using Microsoft.AspNetCore.Html;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 versions of the shared partials (Task 2.0): K/_DataStatus, K/_ApiProblem, K/_CopyButton and the page header's title id.</summary>
public class SharedPartialTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 12, 5, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task DataStatus_shows_age_local_time_and_stale_badge()
    {
        using var site = new SiteFactory();
        var vm = new DataStatusVm(true, Stamp, null, null, AgeSeconds: 3 * 3600);

        var html = await RenderAsync(site, "K/_DataStatus", vm);

        Assert.Contains("class=\"k-data-status k-data-status--stale\"", html);
        Assert.Contains("k-data-status__age", html);
        Assert.Contains("<time datetime=\"2026-12-05T09:30:00Z\" data-local=\"both\">2026-12-05 09:30 UTC</time>", html);
        Assert.Contains("class=\"k-badge k-data-status__stale\" data-status-stale", html);
        Assert.DoesNotContain("<form", html);
        Assert.DoesNotContain("class=\"data-status", html);
    }

    [Fact]
    public async Task DataStatus_fresh_data_has_no_stale_badge_and_nothing_renders_without_data()
    {
        using var site = new SiteFactory();

        var fresh = await RenderAsync(site, "K/_DataStatus", new DataStatusVm(false, Stamp, null, null, 30));
        Assert.DoesNotContain("data-status-stale", fresh);
        Assert.DoesNotContain("--stale", fresh);

        var none = await RenderAsync(site, "K/_DataStatus", new DataStatusVm(false, null, null, null));
        Assert.True(string.IsNullOrWhiteSpace(none));
    }

    [Fact]
    public async Task DataStatus_refresh_form_keeps_the_script_hooks_and_antiforgery()
    {
        using var site = new SiteFactory();
        var vm = new DataStatusVm(false, Stamp, "alliance/1", RefreshDecision.Yes, 600);

        var html = await RenderAsync(site, "K/_DataStatus", vm, "?a=1&refreshed=1");

        // refresh.js finds form.data-status-form, button[type=submit][data-refresh] and its data-busy-label.
        Assert.Matches("<form method=\"post\" action=\"/refresh\" class=\"data-status-form k-data-status__form\"", html);
        Assert.Contains("name=\"resourceKey\" value=\"alliance/1\"", html);
        Assert.Contains("name=\"returnUrl\" value=\"/roster?a=1\"", html);
        Assert.Contains("__RequestVerificationToken", html);
        Assert.Matches("<button[^>]*type=\"submit\"[^>]*data-refresh[^>]*data-busy-label=\"Refreshing…\"|<button[^>]*data-busy-label=\"Refreshing…\"[^>]*type=\"submit\"", html);
        Assert.Contains("k-btn k-btn--glass k-btn--sm", html);
        // The flag the refresh endpoint left in the URL is read out once.
        Assert.Contains("role=\"status\" data-refresh-result=\"1\"", html);
        Assert.Contains("Refreshed with the latest data.", html);
    }

    [Fact]
    public async Task DataStatus_says_why_a_refresh_is_blocked()
    {
        using var site = new SiteFactory();

        var wait = await RenderAsync(site, "K/_DataStatus", new DataStatusVm(false, Stamp, "k", RefreshDecision.No(RefreshBlock.TooSoon, TimeSpan.FromMinutes(7)), 60));
        Assert.Contains("<span class=\"k-data-status__limit\" data-refresh-limit>Next refresh in 7 min</span>", wait);
        Assert.DoesNotContain("<form", wait);

        var cap = await RenderAsync(site, "K/_DataStatus", new DataStatusVm(false, Stamp, "k", RefreshDecision.No(RefreshBlock.HourlyCapReached), 60));
        Assert.Contains("Hourly limit reached", cap);

        var ar = await RenderAsync(site, "K/_DataStatus", new DataStatusVm(false, Stamp, "k", RefreshDecision.No(RefreshBlock.HourlyCapReached), 60), culture: "ar");
        Assert.DoesNotContain("Hourly limit reached", ar);
        Assert.Contains("data-refresh-limit", ar);
    }

    [Fact]
    public async Task ApiProblem_renders_nothing_for_ok_and_a_tone_per_status()
    {
        using var site = new SiteFactory();

        Assert.True(string.IsNullOrWhiteSpace(await RenderAsync(site, "K/_ApiProblem", MightPulseStatus.Ok)));

        var quota = await RenderAsync(site, "K/_ApiProblem", MightPulseStatus.QuotaExhausted);
        Assert.Contains("class=\"k-notice k-notice--warn notice--warn\" role=\"alert\" data-problem=\"QuotaExhausted\"", quota);
        Assert.Contains("class=\"k-notice__text notice-text\"", quota);
        Assert.Contains("data allowance", quota);

        var missing = await RenderAsync(site, "K/_ApiProblem", MightPulseStatus.NotFound);
        Assert.Contains("k-notice--error", missing);
        Assert.Contains("No record of that was found", missing);
    }

    [Fact]
    public async Task ApiProblem_pending_is_a_status_with_the_reload_button_the_scripts_reveal()
    {
        using var site = new SiteFactory();

        var html = await RenderAsync(site, "K/_ApiProblem", MightPulseStatus.Pending);

        Assert.Contains("k-notice--info notice--wait\" role=\"status\" data-problem=\"Pending\"", html);
        Assert.Contains("data-stalled-text=\"", html);
        Assert.Matches("<button[^>]*data-reload[^>]*hidden", html);
        Assert.DoesNotContain("data-fetching-key", html);
    }

    [Fact]
    public async Task ApiProblem_fetching_carries_the_poller_attributes()
    {
        using var site = new SiteFactory();
        var viewData = new Dictionary<string, object?> { [FetchingViewData.Key] = "alliance/1" };

        var html = await RenderAsync(site, "K/_ApiProblem", MightPulseStatus.Pending, viewData: viewData);

        Assert.Contains("data-fetching-key=\"alliance/1\"", html);
        Assert.Matches("data-poll-seconds=\"\\d+\" data-poll-max=\"\\d+\"", html);
        Assert.Contains("data-unavailable-text=", html);
        Assert.Contains("data-notfound-text=", html);
        Assert.Contains("Fetching the latest data", html);
    }

    [Fact]
    public async Task CopyButton_is_a_tap_to_copy_button_with_both_states_and_a_localized_label()
    {
        using var site = new SiteFactory();

        var html = await RenderAsync(site, "K/_CopyButton", "12<3>45");

        Assert.Contains("<button type=\"button\" class=\"k-copy\" data-copy=\"12&lt;3&gt;45\"", html);
        Assert.Contains("aria-label=\"Copy 12&lt;3&gt;45\"", html);
        Assert.Contains("class=\"k-copy__icon\"", html);
        Assert.Contains("class=\"k-copy__done\"", html);

        var ar = await RenderAsync(site, "K/_CopyButton", "123", culture: "ar");
        Assert.DoesNotContain("aria-label=\"Copy 123\"", ar);
    }

    [Fact]
    public void Css_gives_the_copy_button_a_44px_target_and_a_copied_state()
    {
        var css = File.ReadAllText(Path.Combine(RepoPaths.AppRoot(), "wwwroot", "css", "v2", "app", "36-data-status.css"));

        Assert.Matches(@"\.k-copy \{[^}]*inline-size: var\(--k-tap\);[^}]*block-size: var\(--k-tap\);", css);
        Assert.Contains(".k-copy[data-copied]", css);
        Assert.Contains(".k-data-status__refresh.is-busy::before", css);
    }

    [Fact]
    public async Task PageHeader_title_id_is_optional()
    {
        using var site = new SiteFactory();

        var withId = await RenderAsync(site, "K/_PageHeader", new KPageHeaderVm("Alliances", TitleId: "alliances-title"));
        Assert.Contains("<h1 class=\"k-page-title\" id=\"alliances-title\" dir=\"auto\">Alliances</h1>", withId);

        var without = await RenderAsync(site, "K/_PageHeader", new KPageHeaderVm("Alliances"));
        Assert.Contains("<h1 class=\"k-page-title\" dir=\"auto\">Alliances</h1>", without);
        Assert.DoesNotContain(" id=", Regex.Match(without, "<h1[^>]*>").Value);
    }

    [Fact]
    public async Task Row_image_hides_the_referrer_and_reserves_its_size()
    {
        using var site = new SiteFactory();

        var html = await RenderAsync(site, "K/_Row", new KRowVm("/kingdoms/1", new KAvatarVm("https://cdn.example/b.png", "1", 44), "Kingdom 1", null, null, null));

        Assert.Matches("<img [^>]*referrerpolicy=\"no-referrer\"", html);
        Assert.Matches("<img [^>]*width=\"44\" height=\"44\"", html);
    }

    [Fact]
    public async Task Row_trailing_value_carries_a_hidden_label_for_screen_readers()
    {
        using var site = new SiteFactory();

        var labelled = await RenderAsync(site, "K/_Row", new KRowVm("/p/1", null, "Ann", null, "9.1M", null, null, "Power"));
        var bare = await RenderAsync(site, "K/_Row", new KRowVm("/p/1", null, "Ann", null, "9.1M", null));

        Assert.Matches(@"k-row__trailing[^>]*><span class=""k-sr""[^>]*>Power </span>9.1M</span>", labelled);
        Assert.DoesNotContain("k-sr", bare);
    }

    [Fact]
    public async Task PageHeader_title_content_replaces_the_plain_title_in_the_heading_only()
    {
        using var site = new SiteFactory();
        var vm = new KPageHeaderVm("[ABC] Name", TitleContent: new HtmlString("<bdi dir=\"ltr\">[ABC]</bdi> <bdi dir=\"auto\">Name</bdi>"));

        var html = await RenderAsync(site, "K/_PageHeader", vm);

        Assert.Contains("dir=\"auto\"><bdi dir=\"ltr\">[ABC]</bdi> <bdi dir=\"auto\">Name</bdi></h1>", html);
        Assert.DoesNotContain("[ABC] Name", html);
    }

    [Fact]
    public async Task PageHeader_writes_a_builder_title_into_the_tuck_bar_and_the_heading()
    {
        using var site = new SiteFactory();
        var builder = new Microsoft.AspNetCore.Html.HtmlContentBuilder();
        builder.AppendHtml("<bdi dir=\"ltr\">[").Append("ABC").AppendHtml("]</bdi> <bdi dir=\"auto\">").Append("Name").AppendHtml("</bdi>");
        var vm = new KPageHeaderVm("[ABC] Name", TitleContent: builder);

        var html = await RenderAsync(site, "K/_PageHeader", vm);

        var bar = System.Text.RegularExpressions.Regex.Match(html, "k-title-bar-text\"[^>]*>(.*?)</span></div>", System.Text.RegularExpressions.RegexOptions.Singleline);
        var h1 = System.Text.RegularExpressions.Regex.Match(html, "<h1[^>]*>(.*?)</h1>", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.Contains("ABC", bar.Groups[1].Value);
        Assert.Contains("Name", bar.Groups[1].Value);
        Assert.Equal(bar.Groups[1].Value, h1.Groups[1].Value);
    }

    [Fact]
    public async Task PageHeader_rich_lead_replaces_the_plain_lead()
    {
        using var site = new SiteFactory();
        var vm = new KPageHeaderVm("Player", "plain", LeadContent: new HtmlString("Governor <span dir=\"ltr\">1234</span>"));

        var html = await RenderAsync(site, "K/_PageHeader", vm);

        Assert.Contains("<p class=\"k-page-lead\">Governor <span dir=\"ltr\">1234</span></p>", html);
        Assert.DoesNotContain("plain", html);
    }

    private static async Task<string> RenderAsync(
        SiteFactory site,
        string partial,
        object model,
        string queryString = "",
        string culture = "en",
        Dictionary<string, object?>? viewData = null
    )
    {
        using var scope = site.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Path = "/roster";
        http.Request.QueryString = new QueryString(queryString);
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
        var found = engine.GetView(null, $"~/Views/Shared/{partial}.cshtml", isMainPage: false);
        Assert.True(found.Success, $"partial {partial} was not found");

        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            await using var writer = new StringWriter();
            var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
            foreach (var (key, value) in viewData ?? [])
                data[key] = value;
            var context = new ViewContext(
                actionContext,
                found.View,
                data,
                new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()),
                writer,
                new HtmlHelperOptions()
            );
            await found.View.RenderAsync(context);
            return writer.ToString();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}
