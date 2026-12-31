using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kingshot_Utils.Journeys.Journeys;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys.Screens;

/// <summary>
/// A design audit of every page: each HTML route of <see cref="RouteCatalog"/> and each extra address in <c>screens.txt</c>, as the
/// visitor kinds that may open it, in English and Arabic, at a phone and a desktop width. For every page it saves a full-page picture
/// and a JSON file of what a machine can measure (see <c>page-audit.js</c>): cut-off text, small tap targets, text left in the other
/// language, sideways scroll at 320 px and at double text size, the axe accessibility rules, and colour contrast in all five themes.
/// It reports, it never fails a page: the reader decides. Opt-in like <see cref="ScreenshotTests"/>: it runs only when
/// <c>PAGE_AUDIT_DIR</c> names a folder (the page-audit workflow sets it).
/// </summary>
public sealed class PageAuditTests(JourneySite site, Browser browser) : IJourney
{
    private static readonly string[] Themes = ["night", "day", "ember", "jade", "contrast"];

    private sealed record Item(string Audience, string Path, string Slug, int Width, string Language);

    [PageAuditFact]
    public async Task Audit_every_page()
    {
        var folder = Environment.GetEnvironmentVariable(PageAuditFactAttribute.FolderVariable)!;
        Directory.CreateDirectory(folder);
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Screens", "page-audit.js"));
        // axe-core is not a dependency of the repository: the workflow downloads it and names the file here. Without it the rest still runs.
        var axeFile = Environment.GetEnvironmentVariable("AXE_PATH");
        var axe = string.IsNullOrWhiteSpace(axeFile) ? null : await File.ReadAllTextAsync(axeFile);

        var items = MineOf(Items());
        var opened = 0;
        foreach (var visit in items.GroupBy(i => (i.Audience, i.Width, i.Language)))
        {
            await JourneyPage.RunAsync(
                browser,
                site.BaseUrl,
                visit.Key.Width,
                visit.Key.Language,
                nameof(PageAuditTests),
                async journey =>
                {
                    // Reduced motion shows every page at rest: nothing is caught halfway through an entrance. Dark, so the site's automatic theme
                    // is Night, the look the design is made for; the contrast part still goes through all five themes.
                    await journey.Page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce, ColorScheme = ColorScheme.Dark });
                    if (visit.Key.Audience == "user")
                        await SignInJourney.SignInAsSeededUserAsync(journey);
                    else if (visit.Key.Audience == "owner")
                        await ScreenshotTests.SignInAsOwnerAsync(journey);

                    foreach (var item in visit)
                    {
                        await AuditAsync(journey, item, folder, script, axe);
                        opened++;
                    }
                }
            );
        }

        Assert.True(opened > 0, "No page to audit: check PAGE_AUDIT_MATCH and PAGE_AUDIT_SHARD.");
    }

    private static async Task AuditAsync(JourneyPage journey, Item item, string folder, string script, string? axe)
    {
        var page = journey.Page;
        var name = $"{item.Audience}-{item.Slug}-{item.Width}-{item.Language}";
        var result = new JsonObject
        {
            ["audience"] = item.Audience,
            ["path"] = item.Path,
            ["width"] = item.Width,
            ["language"] = item.Language,
        };
        try
        {
            var response = await page.GotoAsync(journey.BaseUrl + item.Path, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
            result["status"] = response?.Status;
            result["landed"] = new Uri(page.Url).PathAndQuery;
            await ScreenshotTests.SettleAsync(page);
            result["page"] = await EvaluateAsync(page, script, "measure");

            if (item.Width == JourneyPage.PhoneWidth)
            {
                await page.SetViewportSizeAsync(320, journey.Height);
                result["at320"] = await EvaluateAsync(page, script, "overflow");
                await page.SetViewportSizeAsync(item.Width, journey.Height);
                result["atDoubleText"] = await EvaluateAsync(page, script, "doubleText");
            }

            if (axe is not null)
            {
                await page.EvaluateAsync("() => { " + axe + "\n }");
                result["axe"] = await EvaluateAsync(page, script, "axe");
                if (item is { Width: JourneyPage.PhoneWidth, Language: "en" })
                {
                    var contrast = new JsonObject();
                    foreach (var theme in Themes)
                        contrast[theme] = await EvaluateAsync(page, script, "contrast:" + theme);
                    result["contrast"] = contrast;
                }
            }

            await ScreenshotTests.MakeFixedBarsFlowAsync(page);
            await page.ScreenshotAsync(
                new PageScreenshotOptions
                {
                    Path = Path.Combine(folder, name + ".jpg"),
                    Type = ScreenshotType.Jpeg,
                    Quality = 80,
                    FullPage = true,
                    Animations = ScreenshotAnimations.Disabled,
                }
            );
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
        {
            // One page that cannot be measured must not hide the other hundreds; its file says why.
            result["failed"] = ex.Message;
        }

        await File.WriteAllTextAsync(Path.Combine(folder, name + ".json"), result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Runs one part of <c>page-audit.js</c> and returns its JSON.</summary>
    private static async Task<JsonNode?> EvaluateAsync(IPage page, string script, string part) =>
        JsonNode.Parse(await page.EvaluateAsync<string>(script, part));

    /// <summary>
    /// Every page at every layout. A page anyone may open is audited as a member (what most visitors see) at both widths and as a guest
    /// on a phone (a shared link opened signed out).
    /// </summary>
    private List<Item> Items()
    {
        var pages = new List<(string Audience, string Path, string Slug)>();
        foreach (var sample in RouteCatalog.All.Where(s => s.Kind == PageKind.Html))
        {
            var path = RouteCatalog.UrlFor(sample, site.Seeded);
            var slug = ScreenList.Slug(Regex.Replace(sample.Template, ":[a-z]+", ""));
            if (sample.Access == PageAccess.Owner)
            {
                pages.Add(("owner", path, slug));
                continue;
            }
            pages.Add(("user", path, slug));
            if (sample.Access == PageAccess.Anyone)
                pages.Add(("guest", path, slug));
        }

        // screens.txt also names states the catalog has one sample for only (searches, a week view, the error pages).
        var values = ScreenshotTests.PlaceholderValues(site.Seeded);
        var known = pages.Select(p => p.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var target in ScreenList.Read(Path.Combine(AppContext.BaseDirectory, "Screens", "screens.txt")))
        {
            var path = ScreenList.Resolve(target.Path, values);
            if (!known.Add(path))
                continue;
            pages.Add((target.Audience == "guest" ? "user" : target.Audience, path, ScreenList.Slug(target.Path)));
        }

        var only = Environment.GetEnvironmentVariable("PAGE_AUDIT_MATCH");
        if (!string.IsNullOrWhiteSpace(only))
        {
            var parts = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            pages = pages.Where(p => parts.Any(part => p.Path.Contains(part, StringComparison.Ordinal))).ToList();
        }

        return (
            from page in pages
            from language in new[] { "en", "ar" }
            from width in page.Audience == "guest" ? new[] { JourneyPage.PhoneWidth } : [JourneyPage.PhoneWidth, JourneyPage.DesktopWidth]
            select new Item(page.Audience, page.Path, page.Slug, width, language)
        ).ToList();
    }

    /// <summary>This machine's share of the pages: <c>PAGE_AUDIT_SHARD</c> is <c>index/count</c>; without it, all of them.</summary>
    private static List<Item> MineOf(List<Item> items)
    {
        var shard = Environment.GetEnvironmentVariable("PAGE_AUDIT_SHARD");
        if (string.IsNullOrWhiteSpace(shard))
            return items;
        var parts = shard.Split('/').Select(p => int.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        // By page, not by capture: one page's layouts land in one artifact.
        return items.GroupBy(i => (i.Audience, i.Path)).Where((_, index) => index % parts[1] == parts[0]).SelectMany(g => g).ToList();
    }
}

/// <summary>Runs only when <c>PAGE_AUDIT_DIR</c> is set to a folder; otherwise the test is skipped with the reason.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PageAuditFactAttribute : FactAttribute
{
    public const string FolderVariable = "PAGE_AUDIT_DIR";

    public PageAuditFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FolderVariable)))
            Skip = $"Set {FolderVariable} to a folder outside the repository to audit every page.";
    }
}
