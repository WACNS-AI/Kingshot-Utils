using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// Holds every HTML page to its time ceiling. It runs in the Timing-sensitive collection so no other test of that collection
/// loads the machine while a median is measured.
/// </summary>
[Collection(TimingSensitive.Name)]
public sealed class SpeedTimeTests(SpeedSite env, ITestOutputHelper output) : IClassFixture<SpeedSite>
{
    public static IEnumerable<object[]> HtmlTemplates() =>
        RouteCatalog.All.Where(s => s.Kind == PageKind.Html).Select(s => new object[] { s.Template });

    [Theory]
    [MemberData(nameof(HtmlTemplates))]
    public async Task Page_stays_under_its_time_ceiling(string template)
    {
        var sample = RouteCatalog.All.Single(s => s.Template == template);
        using var counter = QueryCounter.Start(env.DatabaseName);

        var median = await PageProbe.MedianMsAsync(env, sample, counter);

        output.WriteLine($"SPEED|{template}|-|{median}");
        var ceiling = SpeedCeilings.Load()[template];
        Assert.True(median <= ceiling.Ms, $"{template}: median {median} ms, ceiling {ceiling.Ms} ms (in {SpeedCeilings.FileName})");
    }
}
