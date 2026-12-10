using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Pages;

/// <summary>The seeded site and one signed-in session per kind of visitor and culture, shared by every test of the class.</summary>
public sealed class EveryRouteSite : IAsyncLifetime
{
    public SeededSite Site { get; private set; } = null!;
    public HttpClient Guest { get; private set; } = null!;
    public AdminSession OwnerEn { get; private set; } = null!;
    public AdminSession OwnerAr { get; private set; } = null!;
    public UserSession UserEn { get; private set; } = null!;
    public UserSession UserAr { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Site = await SeededSite.CreateAsync(f => f.WithPlansPageAtDefault());
        Guest = Site.Guest();
        OwnerEn = await Site.OwnerAsync();
        OwnerAr = await Site.OwnerAsync();
        UserEn = await Site.UserAsync();
        UserAr = await Site.UserAsync();
        OwnerAr.SetCookie(EveryRouteTests.CultureCookie, EveryRouteTests.CultureValue("ar"));
        UserAr.SetCookie(EveryRouteTests.CultureCookie, EveryRouteTests.CultureValue("ar"));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        Guest?.Dispose();
        if (Site is not null)
            await Site.DisposeAsync();
    }
}

/// <summary>
/// Opens every GET page of the site, in English and Arabic, on one seeded site: the catalog is complete, every page has one
/// frame (one h1, one main, the right lang and dir), and every other route answers what the catalog says.
/// </summary>
public sealed class EveryRouteTests(EveryRouteSite env) : IClassFixture<EveryRouteSite>
{
    public const string CultureCookie = ".AspNetCore.Culture";

    public static string CultureValue(string culture) => $"c%3D{culture}%7Cuic%3D{culture}";

    private static RouteSample Sample(string template) => RouteCatalog.All.Single(s => s.Template == template);

    public static IEnumerable<object[]> HtmlPagesInBothLanguages() =>
        RouteCatalog.All.Where(s => s.Kind == PageKind.Html).SelectMany(s => new[] { "en", "ar" }.Select(c => new object[] { s.Template, c }));

    public static IEnumerable<object[]> NonHtmlRoutes() => RouteCatalog.All.Where(s => s.Kind != PageKind.Html).Select(s => new object[] { s.Template });

    public static IEnumerable<object[]> RoutesBehindSignIn() =>
        RouteCatalog.All.Where(s => s.Access != PageAccess.Anyone).Select(s => new object[] { s.Template });

    /// <summary>The key a route has in the catalog: its pattern, or controller/action for the conventional route.</summary>
    private static string Key(RouteEndpoint endpoint)
    {
        var raw = endpoint.RoutePattern.RawText!;
        if (!raw.StartsWith("{controller=", StringComparison.Ordinal))
            return raw;
        var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()!;
        return $"{action.ControllerName}/{action.ActionName}";
    }

    [Fact]
    public void Every_GET_route_is_in_the_catalog()
    {
        var routes = env.Site.Factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>() is not { } methods || methods.HttpMethods.Contains("GET"))
            .Select(Key)
            .ToHashSet(StringComparer.Ordinal);
        var listed = RouteCatalog.All.Select(s => s.Template).ToList();

        var duplicated = listed.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        var missing = routes.Except(listed).Order().ToList();
        var unknown = listed.Except(routes).Order().ToList();

        Assert.True(
            missing.Count == 0 && unknown.Count == 0 && duplicated.Count == 0,
            $"Routes missing from RouteCatalog.All:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}{Environment.NewLine}"
                + $"Catalog entries with no route:{Environment.NewLine}{string.Join(Environment.NewLine, unknown)}{Environment.NewLine}"
                + $"Catalog entries listed twice:{Environment.NewLine}{string.Join(Environment.NewLine, duplicated)}"
        );
    }

    private async Task<HttpResponseMessage> OpenAsync(RouteSample sample, string culture = "en", HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        var url = RouteCatalog.UrlFor(sample, env.Site);
        var arabic = culture == "ar";
        switch (sample.Access)
        {
            case PageAccess.Owner:
                return await (arabic ? env.OwnerAr : env.OwnerEn).GetAsync(url, completion);
            case PageAccess.User:
                return await (arabic ? env.UserAr : env.UserEn).GetAsync(url);
            default:
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    // A guest has no cookies, so the culture goes on the request.
                    request.Headers.Add("Cookie", $"{CultureCookie}={CultureValue(culture)}");
                    return await env.Guest.SendAsync(request, completion);
                }
        }
    }

    [Theory]
    [MemberData(nameof(HtmlPagesInBothLanguages))]
    public async Task Html_pages_have_one_frame(string template, string culture)
    {
        var sample = Sample(template);
        using var response = await OpenAsync(sample, culture);
        var html = await response.Content.ReadAsStringAsync();
        var where = $"{RouteCatalog.UrlFor(sample, env.Site)} ({culture})";

        Assert.True((int)response.StatusCode == RouteCatalog.ExpectedStatus(sample), $"{where}: status {(int)response.StatusCode}");
        Assert.True(Regex.Count(html, @"<h1[\s>]") == 1, $"{where}: {Regex.Count(html, @"<h1[\s>]")} <h1> elements, expected 1");
        Assert.True(Regex.Count(html, @"<main[\s>]") == 1, $"{where}: {Regex.Count(html, @"<main[\s>]")} <main> elements, expected 1");
        Assert.True(!html.Contains("bootstrap", StringComparison.OrdinalIgnoreCase) && !html.Contains("data-bs-"), $"{where}: the page still refers to the CSS framework");
        // The canonical address is the page's own path on this host with its query sorted (the samples carry no tracking tags).
        var expected = "http://localhost" + SortedQuery(RouteCatalog.UrlFor(sample, env.Site));
        // A set-password link is a secret: its canonical address carries the redacted path, never the token.
        if (template == "account/set-password/{token}")
            expected = "http://localhost/account/set-password/***";
        // So is a removal request's status link.
        if (template == "privacy/removal/{token}")
            expected = "http://localhost/privacy/removal/***";
        var canonical = Regex.Matches(html, @"<link rel=""canonical"" href=""([^""]*)""/>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
        // Every owner page, the owner sign-in and the style guide are drawn in the admin shell (_AdminLayout), which carries no canonical link.
        if (!template.StartsWith("admin", StringComparison.Ordinal))
            Assert.True(
                canonical.Count == 1 && canonical[0] == expected,
            $"{where}: canonical {string.Join(", ", canonical)}, expected one {expected}"
        );
        // Every page outside the owner's admin shell opens with the page header, which holds its h1.
        if (!InAdminShell(template))
            Assert.True(
                Regex.IsMatch(html, @"<header class=""(?:kc-page-head|k-page-header)[^""]*"">(?:(?!</header>).)*<h1 class=""(?:kc-page-title|k-page-title)""", RegexOptions.Singleline),
                $"{where}: the h1 is not in the page header (Kc/_PageHeader or K/_PageHeader)"
            );
        var dir = culture == "ar" ? "rtl" : "ltr";
        var tag = Regex.Match(html, @"<html[^>]*>").Value;
        Assert.True(
            Regex.IsMatch(tag, $@"\slang=""{culture}""") && Regex.IsMatch(tag, $@"\sdir=""{dir}"""),
            $"{where}: expected lang=\"{culture}\" dir=\"{dir}\" on <html>, found: {tag}"
        );
    }

    /// <summary>A local URL with its query parameters sorted by name, then value, as the canonical link writes them.</summary>
    private static string SortedQuery(string url)
    {
        var parts = url.Split('?', 2);
        if (parts.Length == 1 || parts[1].Length == 0)
            return parts[0];
        var pairs = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(parts[1])
            .OrderBy(q => q.Key, StringComparer.Ordinal)
            .SelectMany(q => q.Value.OrderBy(v => v, StringComparer.Ordinal).Select(v => new KeyValuePair<string, string?>(q.Key, v)));
        return parts[0] + Microsoft.AspNetCore.Http.QueryString.Create(pairs);
    }

    /// <summary>Pages drawn in the owner's admin shell (its h1 comes from the admin nav); the owner sign-in is not one of them.</summary>
    private static bool InAdminShell(string template) => template.StartsWith("admin", StringComparison.Ordinal) && template != "admin/login";

    [Theory]
    [MemberData(nameof(NonHtmlRoutes))]
    public async Task Other_routes_answer_as_listed(string template)
    {
        var sample = Sample(template);
        var url = RouteCatalog.UrlFor(sample, env.Site);
        // The backup streams a whole database dump: read the headers and stop.
        using var response = await OpenAsync(sample, "en", HttpCompletionOption.ResponseHeadersRead);
        var type = response.Content.Headers.ContentType?.MediaType ?? "";

        switch (sample.Kind)
        {
            case PageKind.Json:
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: status {(int)response.StatusCode}");
                Assert.True(type is "application/json" or "application/manifest+json", $"{url}: content type {type}");
                break;
            case PageKind.File:
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: status {(int)response.StatusCode}");
                Assert.True(type.Length > 0 && type != "text/html", $"{url}: content type '{type}' is not a file");
                break;
            case PageKind.Standalone:
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: status {(int)response.StatusCode}");
                var standalone = await response.Content.ReadAsStringAsync();
                Assert.Contains("<html", standalone, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("<script", standalone, StringComparison.OrdinalIgnoreCase);
                break;
            case PageKind.Redirect:
                Assert.True((int)response.StatusCode is >= 300 and < 400, $"{url}: status {(int)response.StatusCode}");
                var location = response.Headers.Location;
                // A challenge builds an absolute address on the site's own host; every other redirect is relative.
                var local = location is not null && (location.IsAbsoluteUri ? location.Host == "localhost" : location.OriginalString.StartsWith('/') && !location.OriginalString.StartsWith("//", StringComparison.Ordinal));
                Assert.True(local, $"{url}: redirects to '{location}', not a local address");
                break;
            case PageKind.Partial:
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: status {(int)response.StatusCode}");
                var body = await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
                break;
            default:
                throw new InvalidOperationException($"{url}: {sample.Kind} is checked by Html_pages_have_one_frame");
        }
    }

    [Theory]
    [MemberData(nameof(RoutesBehindSignIn))]
    public async Task Pages_behind_sign_in_send_a_guest_to_sign_in(string template)
    {
        var sample = Sample(template);
        var url = RouteCatalog.UrlFor(sample, env.Site);
        using var response = await env.Guest.GetAsync(url);

        // Two routes answer a guest differently today: the claim-run poll is a script endpoint (401, no page to send them to),
        // and the owner-only Quiet list is a hidden feature, which looks like a page that does not exist (404).
        var expected = template switch
        {
            "claims/run/{id:long}" => HttpStatusCode.Unauthorized,
            "history/quiet" => HttpStatusCode.NotFound,
            _ => HttpStatusCode.Redirect,
        };
        Assert.True(response.StatusCode == expected, $"{url}: status {(int)response.StatusCode}, expected {(int)expected}");
        if (expected == HttpStatusCode.Redirect)
        {
            // The sign-in challenge builds an absolute address; the owner area uses a relative one.
            var location = response.Headers.Location is { } l ? new Uri(new Uri("http://localhost"), l).PathAndQuery : "";
            Assert.True(location.StartsWith("/signin", StringComparison.Ordinal), $"{url}: a guest goes to '{location}'");
        }
    }

    /// <summary>
    /// The login and claim pages are open to anyone, so what they do depends on who opens them. Pinned as they are today.
    /// </summary>
    [Fact]
    public async Task Admin_login_and_claim_answer_as_pinned()
    {
        static string Show(HttpResponseMessage r) =>
            $"{(int)r.StatusCode} {(r.Headers.Location is { } l ? new Uri(new Uri("http://localhost"), l).PathAndQuery : "")}".Trim();

        var seen = new List<string>();
        foreach (var url in new[] { "/admin/login", "/admin/claim" })
        {
            using var guest = await env.Guest.GetAsync(url);
            seen.Add($"guest {url}: {Show(guest)}");
            using var owner = await env.OwnerEn.GetAsync(url);
            seen.Add($"owner {url}: {Show(owner)}");
        }

        // The claim form is for a signed-in account, and only while the site has no owner account yet (the seeded site has none).
        using var user = await env.UserEn.GetAsync("/admin/claim");
        seen.Add($"user /admin/claim: {Show(user)}");

        Assert.Equal(
            [
                "guest /admin/login: 200",
                "owner /admin/login: 200",
                "guest /admin/claim: 302 /signin?returnUrl=%2Fadmin%2Fclaim",
                "owner /admin/claim: 302 /signin?returnUrl=%2Fadmin%2Fclaim",
                "user /admin/claim: 200",
            ],
            seen
        );
    }
}
