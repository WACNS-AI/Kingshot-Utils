using Kingshot_Utils.Tests.Pages;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// Holds every HTML page to its query ceiling, and checks that ceilings.json lists exactly the HTML routes. The time
/// ceiling is in <see cref="SpeedTimeTests"/>, which runs apart from the other tests.
/// </summary>
public sealed class SpeedTests(SpeedSite env, ITestOutputHelper output) : IClassFixture<SpeedSite>
{
    [Fact]
    public void Every_html_route_has_a_ceiling()
    {
        var html = RouteCatalog.All.Where(s => s.Kind == PageKind.Html).Select(s => s.Template).ToList();
        var ceilings = SpeedCeilings.Load();

        var missing = html.Except(ceilings.Keys).Order().ToList();
        var stale = ceilings.Keys.Except(html).Order().ToList();

        Assert.True(
            missing.Count == 0 && stale.Count == 0,
            $"HTML routes with no ceiling in {SpeedCeilings.FileName}:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}{Environment.NewLine}"
                + $"Ceilings for routes that no longer exist:{Environment.NewLine}{string.Join(Environment.NewLine, stale)}"
        );
    }

    [Theory]
    [MemberData(nameof(HtmlPages.Templates), MemberType = typeof(HtmlPages))]
    public async Task Page_stays_under_its_query_ceiling(string template)
    {
        var sample = RouteCatalog.All.Single(s => s.Template == template);
        using var counter = QueryCounter.Start(env.DatabaseName);

        // One request after a warm-up. The site's clock stands still (SpeedSite), so the frame caches the warm-up filled are
        // still filled, and the count is the page's own commands, the same on every run.
        var queries = await PageProbe.QueriesAsync(env, sample, counter);

        output.WriteLine($"SPEED|{template}|{queries}|-");
        var ceiling = SpeedCeilings.Load()[template];
        Assert.True(
            queries <= ceiling.Queries,
            $"{template}: {queries} queries, ceiling {ceiling.Queries} (in {SpeedCeilings.FileName}). The commands:{Environment.NewLine}"
                + string.Join(Environment.NewLine, counter.LastStatements.Select(sql => "  " + Shorten(sql)))
        );
    }

    private static string Shorten(string sql)
    {
        var line = string.Join(' ', sql.Split((char[])['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 160 ? line : line[..160] + "...";
    }
}
