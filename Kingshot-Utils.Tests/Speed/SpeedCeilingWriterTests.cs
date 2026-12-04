using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// Regenerates ceilings.json from measurements on the machine running it. Set SPEED_WRITE_CEILINGS to the file to write;
/// without it the test is skipped. Each page's query count is the largest of three measured runs; its time is the median
/// of five. Each page gets <see cref="SpeedCeilings.From"/>. The site is built inside the test, so a skipped run boots nothing.
/// </summary>
[Collection(TimingSensitive.Name)]
public sealed class SpeedCeilingWriterTests(ITestOutputHelper output)
{
    [EnvironmentFact("SPEED_WRITE_CEILINGS")]
    public async Task Write_ceilings_from_measurements()
    {
        var path = Environment.GetEnvironmentVariable("SPEED_WRITE_CEILINGS")!;
        var written = new Dictionary<string, Ceiling>(StringComparer.Ordinal);

        var env = new SpeedSite();
        await env.InitializeAsync();
        try
        {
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
        }
        finally
        {
            await ((IAsyncLifetime)env).DisposeAsync();
        }

        SpeedCeilings.Save(path, written);
    }
}
