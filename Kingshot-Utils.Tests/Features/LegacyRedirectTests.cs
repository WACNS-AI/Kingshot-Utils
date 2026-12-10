using System.Net;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>S3-b: the rules of the old-route table (pure), then the middleware on a seeded site.</summary>
public class LegacyRedirectRuleTests
{
    private static LegacyRedirect? Hit(string url, LegacyOptions? options = null, bool pending = false)
    {
        var parts = url.Split('?', 2);
        var query =
            parts.Length == 1
                ? []
                : Microsoft
                    .AspNetCore.WebUtilities.QueryHelpers.ParseQuery(parts[1])
                    .SelectMany(q => q.Value.Select(v => new KeyValuePair<string, string>(q.Key, v ?? "")))
                    .ToList();
        return pending
            ? LegacyRedirects.MatchPending(parts[0], query, options ?? LegacyOptions.Default)
            : LegacyRedirects.Match(parts[0], query, options ?? LegacyOptions.Default);
    }

    private static (int Status, string Location) Answer(string url, LegacyOptions? options = null)
    {
        var hit = Hit(url, options) ?? throw new Xunit.Sdk.XunitException($"{url}: no redirect");
        return (LegacyRedirects.StatusOf(hit, options ?? LegacyOptions.Default), hit.Location);
    }

    [Theory]
    [InlineData("/scout", 301, "/intel")]
    [InlineData("/scout?type=players", 301, "/intel?type=players")]
    [InlineData("/scout?type=Alliances", 301, "/intel?type=alliances")]
    [InlineData("/scout?type=kingdoms", 301, "/intel?type=kingdoms")]
    [InlineData("/scout?type=zzz", 301, "/intel")]
    [InlineData("/scout?type=alliances&compare=1&a=1241:NAM&b=1242:ABC", 301, "/intel/compare?type=alliances&a=1241%3ANAM&b=1242%3AABC")]
    [InlineData("/scout?type=players&compare=1", 301, "/intel/compare?type=players")]
    [InlineData("/scout?type=alliances&a=1241:NAM", 301, "/intel?type=alliances&a=1241%3ANAM")]
    [InlineData("/players", 301, "/intel?type=players")]
    [InlineData("/alliances", 301, "/intel?type=alliances")]
    [InlineData("/players/lookup?id=183828662", 302, "/players/183828662")]
    [InlineData("/players/lookup?id=%D9%A1%D9%A2%20345678", 302, "/players/12345678")]
    [InlineData("/alliances/lookup?kid=1241&tag=A%26b", 302, "/alliances/1241/A%26b")]
    [InlineData("/kingdoms/go?kid=%201241%20", 302, "/kingdoms/1241")]
    [InlineData("/kvk/go?kid=1241", 302, "/kvk/1241")]
    [InlineData("/plans", 302, "/account")]
    // S4-h: the watchlist is now My targets; the owner's Featured list moved to /watchlist/featured.
    [InlineData("/watchlist", 301, "/intel/targets")]
    [InlineData("/watchlist?x=1", 301, "/intel/targets?x=1")]
    // S3-c: the Intel page searches, so the search paths and the text forms of the lookups are active.
    [InlineData("/search?q=x", 301, "/intel?q=x")]
    [InlineData("/players/search?q=x&page=2", 301, "/intel?type=players&q=x&page=2")]
    [InlineData("/alliances/search?q=x", 301, "/intel?type=alliances&q=x")]
    [InlineData("/search/suggest?q=ab", 308, "/intel/suggest?q=ab")]
    [InlineData("/players/suggest?q=ab", 308, "/intel/suggest?type=players&q=ab")]
    [InlineData("/alliances/suggest?q=ab", 308, "/intel/suggest?type=alliances&q=ab")]
    [InlineData("/players/lookup?id=Man%20Of", 302, "/intel?type=players&q=Man%20Of")]
    [InlineData("/alliances/lookup?kid=abc&tag=", 302, "/intel?type=alliances&q=abc")]
    [InlineData("/alliances/lookup?kid=1241&tag=", 302, "/intel?type=alliances&q=1241")]
    [InlineData("/kingdoms/go?kid=abc", 302, "/intel?type=kingdoms&q=abc")]
    // Nothing typed: the idle search page of the kind, so the removed actions are never needed.
    [InlineData("/players/lookup", 302, "/intel?type=players")]
    [InlineData("/players/lookup?id=", 302, "/intel?type=players")]
    [InlineData("/alliances/lookup", 302, "/intel?type=alliances")]
    [InlineData("/alliances/lookup?kid=&tag=", 302, "/intel?type=alliances")]
    [InlineData("/kingdoms/go", 302, "/intel?type=kingdoms")]
    [InlineData("/kingdoms/go?kid=", 302, "/intel?type=kingdoms")]
    public void The_active_rows_answer_the_table(string url, int status, string location) => Assert.Equal((status, location), Answer(url));

    [Theory]
    [InlineData("/Scout/?type=players", "/intel?type=players")]
    [InlineData("/scout/", "/intel")]
    public void The_path_is_exact_but_not_case_sensitive_and_takes_one_trailing_slash(string url, string location) =>
        Assert.Equal(location, Answer(url).Location);

    [Theory]
    [InlineData("/players/lookup?id=183828662&utm_source=a", "/players/183828662?utm_source=a")]
    [InlineData("/kingdoms/go?kid=1241&utm_source=a", "/kingdoms/1241?utm_source=a")]
    [InlineData("/alliances/lookup?kid=1241&tag=NAM&utm_source=a", "/alliances/1241/NAM?utm_source=a")]
    [InlineData("/scout?type=players&utm_source=chat&fbclid=x1", "/intel?type=players&utm_source=chat&fbclid=x1")]
    public void Unknown_query_keys_survive(string url, string location) => Assert.Equal(location, Answer(url).Location);

    [Theory]
    [InlineData("/players/183828662")]
    [InlineData("/players/compare?ids=1,2")]
    [InlineData("/players/suggest-not")]
    [InlineData("/alliances/1241/NAM")]
    [InlineData("/alliances/compare?a=1:A&b=2:B")]
    [InlineData("/kingdoms")]
    [InlineData("/kingdoms/1241")]
    [InlineData("/kingdoms/1241/boards")]
    [InlineData("/kvk")]
    [InlineData("/kvk/1241")]
    [InlineData("/kvk/matchups")]
    [InlineData("/intel")]
    [InlineData("/intel/compare")]
    [InlineData("/gift-codes")]
    [InlineData("/scouting")]
    [InlineData("/kvk/go?kid=abc")]
    [InlineData("/kvk/go")]
    [InlineData("/scout/extra")]
    [InlineData("/")]
    public void Routes_that_still_serve_pages_and_other_paths_are_not_caught(string url) => Assert.Null(Hit(url));

    [Theory]
    [InlineData("/history/quiet?a=1241/NAM")]
    public void Pending_rows_are_not_served(string url)
    {
        Assert.Null(Hit(url));
        Assert.NotNull(Hit(url, pending: true));
    }

    [Theory]
    [InlineData("/events", "/schedule")]
    [InlineData("/events/1241", "/schedule?kingdom=1241")]
    [InlineData("/events/1241?view=week", "/schedule?kingdom=1241&view=week")]
    [InlineData("/events/go?kid=1241", "/schedule?kingdom=1241")]
    [InlineData("/events/go?kid=abc", "/schedule")]
    public void The_events_rows_answer_the_schedule_page(string url, string location) => Assert.Equal(location, Answer(url).Location);

    [Theory]
    [InlineData("/history/quiet?a=1241/NAM", "/alliances/1241/NAM?tab=quiet")]
    public void Pending_rows_know_their_targets(string url, string location) => Assert.Equal(location, Hit(url, pending: true)!.Location);

    [Fact]
    public void Events_with_a_non_numeric_segment_is_not_a_kingdom_row() => Assert.Null(Hit("/events/abc"));

    [Fact]
    public void Suggest_answers_308_so_an_old_cached_page_keeps_working()
    {
        foreach (var url in new[] { "/search/suggest?q=a", "/players/suggest?q=a", "/alliances/suggest?q=a" })
        {
            var hit = Hit(url, new LegacyOptions(true, false))!;
            Assert.Equal(308, LegacyRedirects.StatusOf(hit, new LegacyOptions(true, false)));
        }
    }

    [Fact]
    public void Temporary_mode_makes_the_auto_rows_302_and_leaves_the_others()
    {
        var temporary = new LegacyOptions(true, false);
        Assert.Equal(302, Answer("/scout?type=players", temporary).Status);
        Assert.Equal(302, Answer("/players", temporary).Status);
        Assert.Equal(302, Answer("/players/lookup?id=183828662", temporary).Status);
    }

    [Fact]
    public void Plans_is_left_alone_when_the_plans_page_is_on() => Assert.Null(Hit("/plans", new LegacyOptions(false, true)));

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("https://evil.example")]
    [InlineData("\\\\evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    public void No_visitor_input_ever_reaches_the_path_of_a_target(string evil)
    {
        var e = Uri.EscapeDataString(evil);
        foreach (
            var url in new[]
            {
                $"/players/lookup?id={e}",
                $"/kingdoms/go?kid={e}",
                $"/kvk/go?kid={e}",
                $"/alliances/lookup?kid={e}&tag={e}",
                $"/alliances/lookup?kid=12&tag={e}",
                $"/scout?type={e}",
                $"/search?q={e}",
                "/alliances/lookup?kid=12&tag=" + e[..Math.Min(3, e.Length)],
            }
        )
        {
            var hit = Hit(url);
            if (hit is null)
                continue;
            Assert.StartsWith("/", hit.Location);
            Assert.False(hit.Location.StartsWith("//", StringComparison.Ordinal), $"{url} -> {hit.Location}");
            Assert.DoesNotContain("\\", hit.Location);
            Assert.DoesNotContain("evil", hit.Location.Split('?')[0]);
        }
    }

    [Fact]
    public void No_rule_target_is_itself_a_source_so_nothing_loops()
    {
        var urls = new[]
        {
            "/scout",
            "/scout?type=players",
            "/scout?type=alliances&compare=1&a=1:A&b=2:B",
            "/players",
            "/alliances",
            "/search?q=x",
            "/players/search?q=x",
            "/alliances/search?q=x",
            "/players/lookup?id=183828662",
            "/alliances/lookup?kid=1241&tag=NAM",
            "/kingdoms/go?kid=1241",
            "/kvk/go?kid=1241",
            "/plans",
            "/events",
            "/events/1241",
            "/events/go?kid=1241",
            "/watchlist",
            "/history/quiet?a=1241/NAM",
            "/history/quiet",
            "/search/suggest?q=x",
            "/players/suggest?q=x",
            "/alliances/suggest?q=x",
        };
        foreach (var url in urls)
        {
            var hit = Hit(url) ?? Hit(url, pending: true);
            Assert.NotNull(hit);
            // Followed through both lists (a pending row becomes active later, so its target must not be a source of either).
            Assert.Null(Hit(hit!.Location));
            Assert.Null(Hit(hit.Location, pending: true));
        }
    }

    [Fact]
    public void Every_row_is_listed_once_and_the_two_lists_do_not_overlap()
    {
        var patterns = LegacyRedirects.Active.Concat(LegacyRedirects.Pending).Select(r => r.Pattern).ToList();
        Assert.Equal(patterns.Count, patterns.Distinct().Count());
        Assert.All(
            LegacyRedirects.Active.Concat(LegacyRedirects.Pending),
            r => Assert.Contains(r.Pattern.Split('/')[1], LegacyRedirects.FirstSegments)
        );
    }

    [Fact]
    public void The_request_log_names_a_redirected_request_by_its_old_pattern()
    {
        var context = new DefaultHttpContext();
        Assert.Null(RequestLogMiddleware.RouteOf(context));
        context.Items[RequestLogMiddleware.RouteOverrideKey] = "legacy:/players/search";
        Assert.Equal("legacy:/players/search", RequestLogMiddleware.RouteOf(context));
    }

    [Fact]
    public void The_two_settings_are_in_the_catalog_with_the_defaults_of_the_spec()
    {
        var mode = SettingsCatalog.Find(LegacyRedirectSettings.Mode.Key);
        Assert.Equal("auto", mode.Default);
        Assert.Equal(["auto", "temporary"], mode.Allowed);
        Assert.Equal(false, SettingsCatalog.Find(LegacyRedirectSettings.PlansPageEnabled.Key).Default);
    }
}

/// <summary>The seeded site with the legacy redirects on (the Plans page setting is left at its default, off).</summary>
public sealed class LegacyRedirectSite : IAsyncLifetime
{
    public SeededSite Site { get; private set; } = null!;
    public HttpClient Guest { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Site = await SeededSite.CreateAsync(f => f.WithPlansPageAtDefault());
        Guest = Site.Guest();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        Guest?.Dispose();
        if (Site is not null)
            await Site.DisposeAsync();
    }
}

public class LegacyRedirectMiddlewareTests(LegacyRedirectSite env) : IClassFixture<LegacyRedirectSite>
{
    private ISettings Settings => env.Site.Factory.Services.GetRequiredService<ISettings>();

    private async Task<HttpResponseMessage> SendAsync(string url, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        return await env.Guest.SendAsync(request);
    }

    [Theory]
    [InlineData(
        "/scout?type=alliances&compare=1&a=1241:NAM&b=1242:ABC&utm_source=chat",
        301,
        "/intel/compare?type=alliances&a=1241%3ANAM&b=1242%3AABC&utm_source=chat"
    )]
    [InlineData("/players/lookup?id=183828662", 302, "/players/183828662")]
    [InlineData("/kingdoms/go?kid=1241", 302, "/kingdoms/1241")]
    [InlineData("/kvk/go?kid=1241", 302, "/kvk/1241")]
    [InlineData("/alliances", 301, "/intel?type=alliances")]
    [InlineData("/plans", 302, "/account")]
    // S4-h: the watchlist is now My targets; the owner's Featured list moved to /watchlist/featured.
    [InlineData("/watchlist", 301, "/intel/targets")]
    [InlineData("/watchlist?x=1", 301, "/intel/targets?x=1")]
    public async Task An_old_address_answers_the_stated_status_and_target_in_one_hop(string url, int status, string location)
    {
        using var response = await SendAsync(url);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(location, response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("/scout?type=players")]
    [InlineData("/players")]
    [InlineData("/alliances")]
    [InlineData("/search?q=Zedd")]
    [InlineData("/players/search?q=Zedd")]
    [InlineData("/alliances/search?q=NewAge")]
    [InlineData("/players/lookup?id=Man%20Of")]
    [InlineData("/kingdoms/go?kid=abc")]
    [InlineData("/alliances/lookup?kid=abc&tag=")]
    public async Task The_target_of_a_redirect_is_a_page_not_another_redirect(string url)
    {
        using var first = await SendAsync(url);
        using var second = await SendAsync(first.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Theory]
    [InlineData("/kvk/go?kid=abc")]
    public async Task A_bad_kvk_number_stays_on_the_old_action_for_its_message(string url)
    {
        using var response = await SendAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/search/suggest?q=ungfu", 308, "/intel/suggest?q=ungfu")]
    [InlineData("/players/suggest?q=ungfu", 308, "/intel/suggest?type=players&q=ungfu")]
    [InlineData("/alliances/suggest?q=nam", 308, "/intel/suggest?type=alliances&q=nam")]
    [InlineData("/search?q=Zedd", 301, "/intel?q=Zedd")]
    [InlineData("/players/search?q=Zedd&page=2", 301, "/intel?type=players&q=Zedd&page=2")]
    public async Task The_search_paths_answer_with_the_page_that_replaced_them(string url, int status, string location)
    {
        using var response = await SendAsync(url);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(location, response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_name_lookup_goes_to_the_search_page()
    {
        // S3-c: the Intel page searches, so the middleware answers a name itself.
        using var response = await SendAsync("/players/lookup?id=Man%20Of");
        Assert.Equal("/intel?type=players&q=Man%20Of", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_head_request_is_redirected_too()
    {
        using var response = await SendAsync("/scout?type=players", HttpMethod.Head);
        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal("/intel?type=players", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_post_to_an_old_path_is_not_redirected()
    {
        foreach (var url in new[] { "/players/search?q=x", "/scout", "/players/lookup?id=183828662", "/plans" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>()),
            };
            using var response = await env.Guest.SendAsync(request);
            Assert.False((int)response.StatusCode is >= 300 and < 400, $"POST {url}: {(int)response.StatusCode}");
        }
    }

    [Theory]
    [InlineData("/players/compare?ids=183828662,183828663")]
    [InlineData("/alliances/compare?a=1241:NAM&b=1250:XyZ")]
    [InlineData("/kingdoms")]
    [InlineData("/kvk/matchups")]
    [InlineData("/intel")]
    [InlineData("/watchlist/featured")]
    public async Task Pages_that_still_serve_answer_as_before(string url)
    {
        using var response = await SendAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Pending_rows_leave_the_old_pages_working()
    {
        using var goToEvents = await SendAsync("/events/go?kid=1241");
        Assert.Equal("/schedule?kingdom=1241", goToEvents.Headers.Location!.OriginalString);
    }

    [Fact]
    public void A_pending_row_whose_target_now_exists_must_move_to_active()
    {
        var endpoints = env
            .Site.Factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .Select(e => e.RoutePattern.RawText!.Trim('/').ToLowerInvariant())
            .ToList();
        var done = LegacyRedirects
            .Pending.Where(r => r.TargetProbe is not null && endpoints.Contains(r.TargetProbe.Trim('/').ToLowerInvariant()))
            .Select(r => r.Pattern)
            .ToList();
        Assert.True(
            done.Count == 0,
            "These pending rows now have their target: move them to LegacyRedirects.Active: " + string.Join(", ", done)
        );
    }

    [Fact]
    public async Task The_temporary_mode_turns_the_permanent_redirects_into_302_and_back()
    {
        try
        {
            Assert.True((await Settings.SetAsync(LegacyRedirectSettings.Mode.Key, "\"temporary\"", "test")).Ok);
            using var temporary = await SendAsync("/scout?type=players");
            Assert.Equal(HttpStatusCode.Found, temporary.StatusCode);
        }
        finally
        {
            await Settings.ResetAsync(LegacyRedirectSettings.Mode.Key, "test");
        }

        using var auto = await SendAsync("/scout?type=players");
        Assert.Equal(HttpStatusCode.MovedPermanently, auto.StatusCode);
    }

    [Fact]
    public async Task The_plans_page_opens_again_when_the_owner_switches_it_on_and_the_account_page_follows()
    {
        var user = await env.Site.UserAsync();
        Assert.DoesNotContain("href=\"/plans\"", await (await user.GetAsync("/account")).Content.ReadAsStringAsync());
        try
        {
            Assert.True((await Settings.SetAsync(LegacyRedirectSettings.PlansPageEnabled.Key, "true", "test")).Ok);
            using var plans = await SendAsync("/plans");
            Assert.Equal(HttpStatusCode.OK, plans.StatusCode);
            Assert.Contains("href=\"/plans\"", await (await user.GetAsync("/account")).Content.ReadAsStringAsync());
        }
        finally
        {
            await Settings.ResetAsync(LegacyRedirectSettings.PlansPageEnabled.Key, "test");
        }

        using var off = await SendAsync("/plans");
        Assert.Equal(HttpStatusCode.Found, off.StatusCode);
    }

    [Fact]
    public async Task The_owner_finds_the_two_settings_on_the_settings_page()
    {
        var owner = await env.Site.OwnerAsync();
        var html = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();
        Assert.Contains("data-settings-group=\"nav\"", html);
        Assert.Contains("nav.legacy_redirect_mode", html);
        Assert.Contains("nav.plans_page_enabled", html);
    }
}
