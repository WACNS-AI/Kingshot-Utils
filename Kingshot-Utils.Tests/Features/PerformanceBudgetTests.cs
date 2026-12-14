using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The performance budget (J8): what a phone downloads for each key page, in bytes after gzip (what the network carries; Cloudflare compresses
/// in front of the site), against the numbers recorded in <c>Budget/perf-budget.json</c>. A measure may be at most <c>slackPercent</c> over its
/// recorded number, and must also not sit more than <c>ratchetPercent</c> under it (so a saving is written down, and cannot be quietly spent again).
/// Server time is held by the Speed ceilings (Speed/ceilings.json); the admin traffic page shows the real-world p95. See docs/performance-budget.md.
/// </summary>
public sealed class PerformanceBudgetTests(ITestOutputHelper output)
{
    private const string BudgetFile = "Budget/perf-budget.json";

    private static readonly string[] Routes = ["/privacy", "/signin", "/", "/intel", "/players/183828662"];

    private static readonly string[] Measures = ["htmlGzip", "cssGzip", "jsGzip", "fontPreloadBytes"];

    private static readonly string Wwwroot = Path.Combine(RepoPaths.AppRoot(), "wwwroot");

    private sealed record Budget(int SlackPercent, int RatchetPercent, int MinSlackBytes, double LowDataTotalRatio, Dictionary<string, Dictionary<string, long>> Routes);

    private static Budget LoadBudget()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, BudgetFile)));
        var root = doc.RootElement;
        var routes = root.GetProperty("routes").EnumerateObject().ToDictionary(r => r.Name, r => r.Value.EnumerateObject().ToDictionary(m => m.Name, m => m.Value.GetInt64()));
        return new Budget(
            root.GetProperty("slackPercent").GetInt32(),
            root.GetProperty("ratchetPercent").GetInt32(),
            root.GetProperty("minSlackBytes").GetInt32(),
            root.GetProperty("lowData").GetProperty("totalGzipRatioOfNormal").GetDouble(),
            routes
        );
    }

    private static SiteFactory Site()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        return new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
    }

    /// <summary>Gzip size of <paramref name="text"/> with line endings normalised to LF, so a Windows checkout and CI agree.</summary>
    private static long Gzip(string text)
    {
        using var bytes = new MemoryStream();
        using (var gz = new GZipStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
        {
            var raw = Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n"));
            gz.Write(raw, 0, raw.Length);
        }
        return bytes.Length;
    }

    private static long GzipFile(string path) => Gzip(File.ReadAllText(path));

    internal sealed record Page(string Html, Dictionary<string, long> Measured);

    private static async Task<Page> MeasureAsync(SiteFactory f, string route, bool saveData = false)
    {
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, route);
        if (saveData)
            req.Headers.Add("Save-Data", "on");
        var html = await (await client.SendAsync(req)).Content.ReadAsStringAsync();

        var fonts = Regex
            .Matches(html, "<link rel=\"preload\" href=\"(/fonts/[^\"?]+)[^\"]*\" as=\"font\"")
            .Sum(m => new FileInfo(Path.Combine(Wwwroot, m.Groups[1].Value.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))).Length);
        return new Page(
            html,
            new Dictionary<string, long>
            {
                ["htmlGzip"] = Gzip(html),
                ["cssGzip"] = GzipFile(Path.Combine(Wwwroot, "css", "app.min.css")),
                ["jsGzip"] = BudgetTests.ScriptFiles(html).Sum(GzipFile),
                ["fontPreloadBytes"] = fonts,
            }
        );
    }

    public static TheoryData<string> RouteData() => new(Routes);

    [Fact]
    public void The_budget_file_covers_every_route_and_every_measure_with_real_numbers()
    {
        var budget = LoadBudget();

        Assert.Equal(Routes.Order(), budget.Routes.Keys.Order());
        foreach (var (route, measures) in budget.Routes)
        {
            Assert.Equal(Measures.Order(), measures.Keys.Order());
            Assert.All(measures, m => Assert.True(m.Value > 0, $"{route} {m.Key} is {m.Value}: record the measured number in {BudgetFile}"));
        }
        Assert.InRange(budget.LowDataTotalRatio, 0.1, 1.0);
    }

    [Theory]
    [MemberData(nameof(RouteData))]
    public async Task A_page_stays_inside_its_recorded_budget_and_a_saving_is_written_down(string route)
    {
        var budget = LoadBudget();
        using var f = Site();

        var page = await MeasureAsync(f, route);

        foreach (var measure in Measures)
        {
            var recorded = budget.Routes[route][measure];
            var actual = page.Measured[measure];
            var slack = Math.Max(budget.MinSlackBytes, recorded * budget.SlackPercent / 100);
            var limit = recorded + slack;
            Assert.True(
                actual <= limit,
                $"{route}: {measure} is {actual} bytes; the budget is {recorded} (+{slack} slack = {limit}). Cut what the page sends, or raise it deliberately in {BudgetFile} with a reason in the pull request."
            );

            var floor = recorded - Math.Max(budget.MinSlackBytes, recorded * budget.RatchetPercent / 100);
            Assert.True(
                actual >= floor,
                $"{route}: {measure} is {actual} bytes, much lower than the recorded {recorded}. Good news: lower it in {BudgetFile} so the saving cannot be spent again."
            );
        }
    }

    [Theory]
    [MemberData(nameof(RouteData))]
    public async Task Low_data_mode_sends_no_pictures_fonts_or_motion_and_is_lighter(string route)
    {
        var budget = LoadBudget();
        using var f = Site();

        var normal = await MeasureAsync(f, route);
        var low = await MeasureAsync(f, route, saveData: true);

        // Only the brand marks and crest (small SVGs) may remain as images.
        var images = Regex.Matches(low.Html, "<img\\b[^>]*>").Select(m => m.Value).Where(t => !t.Contains("k-brand-mark") && !t.Contains("k-crest")).ToList();
        Assert.True(images.Count == 0, $"{route}: low-data mode still downloads {images.Count} pictures: {string.Join(" ", images.Take(3))}");
        Assert.DoesNotContain("as=\"font\"", low.Html);
        Assert.DoesNotContain("/js/k/aurora.js", low.Html);
        Assert.DoesNotContain("/js/k/transitions.js", low.Html);
        Assert.Equal(0, low.Measured["fontPreloadBytes"]);

        var normalTotal = normal.Measured["htmlGzip"] + normal.Measured["jsGzip"];
        var lowTotal = low.Measured["htmlGzip"] + low.Measured["jsGzip"];
        Assert.True(
            lowTotal <= normalTotal * budget.LowDataTotalRatio,
            $"{route}: low-data html+js is {lowTotal} bytes gzipped, normal is {normalTotal}; it must be at most {budget.LowDataTotalRatio:0.00} of normal ({BudgetFile} lowData.totalGzipRatioOfNormal)."
        );
    }

    /// <summary>Prints the measured table in the shape of <see cref="BudgetFile"/>, to copy into it when a number is raised or ratcheted down.</summary>
    [Fact]
    public async Task Prints_the_current_numbers()
    {
        using var f = Site();
        var lines = new List<string>();
        double worst = 0;
        foreach (var route in Routes)
        {
            var normal = await MeasureAsync(f, route);
            var low = await MeasureAsync(f, route, saveData: true);
            lines.Add($"    \"{route}\": {{ \"htmlGzip\": {normal.Measured["htmlGzip"]}, \"cssGzip\": {normal.Measured["cssGzip"]}, \"jsGzip\": {normal.Measured["jsGzip"]}, \"fontPreloadBytes\": {normal.Measured["fontPreloadBytes"]} }}");
            var ratio = (double)(low.Measured["htmlGzip"] + low.Measured["jsGzip"]) / (normal.Measured["htmlGzip"] + normal.Measured["jsGzip"]);
            worst = Math.Max(worst, ratio);
            output.WriteLine($"PERF|{route}|low-data html+js is {ratio:0.000} of normal");
        }
        output.WriteLine("PERFJSON|" + string.Join(",\n", lines));
        output.WriteLine($"PERFRATIO|worst low-data ratio {worst:0.000}");
        Assert.NotEmpty(lines);
    }
}
