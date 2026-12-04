using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Journeys.Journeys;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Kingshot_Utils.Journeys.Screens;

/// <summary>
/// Saves a full-page screenshot of each page in <c>screens.txt</c> at a phone, a tablet and a desktop width, in English and Arabic, so a
/// redesign can be compared before and after. Opt-in: it runs only when <c>SCREENSHOTS_DIR</c> names a folder, and is skipped
/// otherwise (see <see cref="ScreenshotFactAttribute"/>).
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ScreenshotTests(JourneySite site, Browser browser)
{
    /// <summary>Anything smaller than this is a blank or broken capture, not a page.</summary>
    private const int MinimumPngBytes = 10 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly (int Width, string Language)[] Layouts =
    [
        (JourneyPage.PhoneWidth, "en"),
        (JourneyPage.PhoneWidth, "ar"),
        (JourneyPage.TabletWidth, "en"),
        (JourneyPage.TabletWidth, "ar"),
        (JourneyPage.DesktopWidth, "en"),
        (JourneyPage.DesktopWidth, "ar"),
    ];

    [ScreenshotFact]
    public async Task Capture_every_page_in_screens_txt_at_each_layout()
    {
        var folder = Environment.GetEnvironmentVariable(ScreenshotFactAttribute.FolderVariable)!;
        Directory.CreateDirectory(folder);

        var targets = ScreenList.Read(Path.Combine(AppContext.BaseDirectory, "Screens", "screens.txt"));
        // SCREENS_MATCH narrows a run to the lines that contain one of the comma-separated texts (a redesign of one group re-captures only that group).
        var only = Environment.GetEnvironmentVariable("SCREENS_MATCH");
        if (!string.IsNullOrWhiteSpace(only))
        {
            var parts = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            targets = targets.Where(t => parts.Any(part => t.Path.Contains(part, StringComparison.Ordinal))).ToList();
        }
        var values = PlaceholderValues(site.Seeded);
        var written = new List<(ScreenList.Target Target, string Slug, int Width, string Language, string File)>();

        foreach (var target in targets)
        {
            var path = ScreenList.Resolve(target.Path, values);
            var slug = ScreenList.Slug(target.Path);
            foreach (var (width, language) in Layouts)
            {
                var file = $"{slug}-{width}-{language}.png";
                await JourneyPage.RunAsync(
                    browser,
                    site.BaseUrl,
                    width,
                    language,
                    "Screenshot-" + slug,
                    async journey =>
                    {
                        await SignInForAsync(target.Audience, journey);
                        await journey.GotoAsync(path);
                        await SettleAsync(journey.Page);
                        await MakeFixedBarsFlowAsync(journey.Page);
                        await journey.Page.ScreenshotAsync(
                            new PageScreenshotOptions
                            {
                                Path = Path.Combine(folder, file),
                                FullPage = true,
                                // Animations, the live clocks and the countdowns (ticked by the countdown and clock scripts every second) change between runs; freezing or
                                // masking them keeps before and after comparable.
                                Animations = ScreenshotAnimations.Disabled,
                                Mask = [journey.Page.Locator(".clock"), journey.Page.Locator("time[data-local]"), journey.Page.Locator("time[data-countdown]")],
                            }
                        );
                    }
                );
                written.Add((target, slug, width, language, file));
            }
        }

        foreach (var item in written)
            AssertIsRealPng(Path.Combine(folder, item.File));

        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), IndexHtml(written));
    }

    /// <summary>Values for the placeholders in <c>screens.txt</c>, taken from the seeded site.</summary>
    private static Dictionary<string, string> PlaceholderValues(SeededSite seeded) =>
        new()
        {
            ["player"] = SeededSite.PlayerId,
            ["kid"] = SeededSite.KingdomId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["tag"] = SeededSite.AllianceTag,
            ["code"] = seeded.SignupCode,
            ["eventid"] = seeded.EventId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["signupid"] = seeded.SignupId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["huntid"] = seeded.HuntId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["codeid"] = seeded.GiftCodeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["errorid"] = seeded.ErrorId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["sitelogid"] = seeded.SiteLogId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["traceid"] = SeededSite.TraceId,
        };

    /// <summary>Signs the visitor in for a <c>user:</c> or <c>owner:</c> line; a guest line is left as it is.</summary>
    private static async Task SignInForAsync(string audience, JourneyPage journey)
    {
        switch (audience)
        {
            case "user":
                await SignInJourney.SignInAsSeededUserAsync(journey);
                break;
            case "owner":
                await SignInAsOwnerAsync(journey);
                break;
        }
    }

    private static async Task SignInAsOwnerAsync(JourneyPage journey)
    {
        var page = journey.Page;
        await journey.GotoAsync("/admin/login");
        await page.GetByLabel(journey.Pick("Password", "كلمة المرور"), new() { Exact = true }).FillAsync(AdminSession.OwnerPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = journey.Pick("Sign in", "تسجيل الدخول"), Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/admin$"));
    }

    /// <summary>
    /// Waits until the page has stopped loading and its fonts are ready. Lazy pictures load only once they scroll into view, so
    /// the page is scrolled down and back first; otherwise the full-page capture would show them missing.
    /// </summary>
    private static async Task SettleAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.EvaluateAsync(
            """
            async () => {
                for (let y = 0; y < document.body.scrollHeight; y += 600) {
                    window.scrollTo(0, y);
                    await new Promise(resolve => setTimeout(resolve, 50));
                }
                window.scrollTo(0, 0);
            }
            """
        );
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
    }

    /// <summary>
    /// A full-page capture draws fixed bars where the viewport was, so the bottom tab bar and the admin action bar would cover
    /// the middle of the page. For the capture only, these bars are put in the page flow so each appears once, in place. The
    /// site itself is unchanged.
    /// </summary>
    private static async Task MakeFixedBarsFlowAsync(IPage page)
    {
        await page.AddStyleTagAsync(
            new PageAddStyleTagOptions
            {
                Content = """
                .tabbar { position: sticky !important; top: auto !important; bottom: auto !important; }
                .admin-actionbar, .shell { position: static !important; }
                """,
            }
        );
    }

    private static void AssertIsRealPng(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(
            bytes.Length > MinimumPngBytes,
            $"{path} is {bytes.Length} bytes; a page screenshot should be larger than {MinimumPngBytes}."
        );
        Assert.True(bytes.Take(PngSignature.Length).SequenceEqual(PngSignature), $"{path} is not a PNG file.");
    }

    /// <summary>A plain page that lists every capture grouped by its path in <c>screens.txt</c>, with a caption for each.</summary>
    private static string IndexHtml(IEnumerable<(ScreenList.Target Target, string Slug, int Width, string Language, string File)> items)
    {
        var html = new StringBuilder();
        html.Append(
            """
            <!DOCTYPE html>
            <html lang="en" dir="ltr">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Page screenshots</title>
            <style>
            body { margin: 24px; font: 15px/1.4 system-ui, sans-serif; background: #f4f4f4; color: #222; }
            h2 { margin: 32px 0 8px; font-size: 18px; }
            .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 16px; align-items: start; }
            figure { margin: 0; background: #fff; padding: 8px; border: 1px solid #ddd; }
            img { display: block; width: 100%; height: auto; border: 1px solid #ccc; }
            figcaption { margin-top: 6px; font-size: 13px; color: #555; }
            </style>
            </head>
            <body>
            <h1>Page screenshots</h1>
            <p>Full-page captures at 390 px, 1024 px and 1280 px, in English and Arabic. Clocks are masked.</p>

            """
        );

        foreach (var group in items.GroupBy(i => i.Target.Label))
        {
            html.Append(FormattableString.Invariant($"<h2>{WebUtility.HtmlEncode(group.Key)}</h2>\n<div class=\"grid\">\n"));
            foreach (var item in group)
            {
                var file = WebUtility.HtmlEncode(item.File);
                var slug = WebUtility.HtmlEncode(item.Slug);
                html.Append(
                    FormattableString.Invariant($"<figure><a href=\"{file}\"><img src=\"{file}\" loading=\"lazy\" alt=\"{slug}\"></a>")
                );
                html.Append(FormattableString.Invariant($"<figcaption>{slug} / {item.Width} px / {item.Language}</figcaption></figure>\n"));
            }
            html.Append("</div>\n");
        }

        html.Append("</body>\n</html>\n");
        return html.ToString();
    }
}

/// <summary>
/// Runs only when <c>SCREENSHOTS_DIR</c> is set to a folder; without it the test is skipped with the reason, so CI and a plain
/// test run never take screenshots.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ScreenshotFactAttribute : FactAttribute
{
    public const string FolderVariable = "SCREENSHOTS_DIR";

    public ScreenshotFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FolderVariable)))
            Skip = $"Set {FolderVariable} to a folder outside the repository to save the page screenshots.";
    }
}

/// <summary>Reads <c>screens.txt</c>: one page per line, with a placeholder resolved from the seeded site.</summary>
internal static class ScreenList
{
    private static readonly Regex Placeholder = new(@"\{(\w+)\}");

    public sealed record Target(string Audience, string Path)
    {
        /// <summary>The line as written, with its audience prefix when it has one: the heading the capture is grouped under.</summary>
        public string Label => Audience == "guest" ? Path : $"{Audience}:{Path}";
    }

    public static List<Target> Read(string file)
    {
        var targets = new List<Target>();
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var audience = "guest";
            var path = line;
            foreach (var prefix in new[] { "user", "owner" })
            {
                if (line.StartsWith(prefix + ":", StringComparison.Ordinal))
                {
                    audience = prefix;
                    path = line[(prefix.Length + 1)..];
                }
            }
            targets.Add(new Target(audience, path));
        }
        return targets;
    }

    /// <summary>Fills each <c>{name}</c> from <paramref name="values"/>; an unknown name is an error, not a guess.</summary>
    public static string Resolve(string path, IReadOnlyDictionary<string, string> values) =>
        Placeholder.Replace(
            path,
            match =>
                values.TryGetValue(match.Groups[1].Value, out var value)
                    ? value
                    : throw new InvalidOperationException(
                        $"screens.txt uses {{{match.Groups[1].Value}}} in '{path}', which has no seeded value."
                    )
        );

    /// <summary>A file-name slug from the path as written: <c>/alliances/{kid}/{tag}</c> becomes <c>alliances-kid-tag</c>.</summary>
    public static string Slug(string path)
    {
        var slug = Regex.Replace(path.Replace("{", "").Replace("}", "").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "home" : slug;
    }
}
