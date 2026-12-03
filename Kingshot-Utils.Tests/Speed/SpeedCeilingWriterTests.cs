using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>A fact that runs only when the named environment variable is set; otherwise it is reported as skipped.</summary>
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(string variable)
    {
        if (Environment.GetEnvironmentVariable(variable) is null)
            Skip = $"Set {variable} to a file path to write new speed ceilings.";
    }
}

/// <summary>
/// Regenerates ceilings.json from measurements on the machine running it. Set SPEED_WRITE_CEILINGS to the file to write;
/// without it the test is skipped. Each page's query count is the largest of three measured runs; its time is the median
/// of five. Each page gets <see cref="SpeedCeilings.From"/>.
/// </summary>
[Collection(TimingSensitive.Name)]
public sealed class SpeedCeilingWriterTests(SpeedSite env, ITestOutputHelper output) : IClassFixture<SpeedSite>
{
    [EnvironmentFact("SPEED_WRITE_CEILINGS")]
    public async Task Write_ceilings_from_measurements()
    {
        var path = Environment.GetEnvironmentVariable("SPEED_WRITE_CEILINGS")!;
        var written = new Dictionary<string, Ceiling>(StringComparer.Ordinal);
        using var counter = QueryCounter.Start(env.DatabaseName);

        foreach (var sample in RouteCatalog.All.Where(s => s.Kind == PageKind.Html))
        {
            var counts = await PageProbe.RepeatedQueriesAsync(env, sample, counter, 3);
            var queries = counts.Max();
            var median = await PageProbe.MedianMsAsync(env, sample, counter);
            output.WriteLine($"SPEED|{sample.Template}|{queries}|{median}");
            output.WriteLine($"VARY|{sample.Template}|{string.Join(",", counts)}");
            written[sample.Template] = SpeedCeilings.From(queries, median);
        }

        SpeedCeilings.Save(path, written);
    }
}
