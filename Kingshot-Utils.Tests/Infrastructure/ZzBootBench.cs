using System.Diagnostics;
using Xunit.Abstractions;

namespace Kingshot_Utils.Tests.Infrastructure;

// TEMPORARY measurement, never merged: what one site start costs, by part.
public sealed class ZzBootBench(ITestOutputHelper output)
{
    [Fact]
    public async Task Bench()
    {
        var rows = new List<double[]>();
        for (var i = 0; i < 40; i++)
        {
            var sw = Stopwatch.StartNew();
            var site = new SiteFactory();
            var rent = sw.Elapsed.TotalMilliseconds;
            var client = site.CreateClient();
            var host = sw.Elapsed.TotalMilliseconds;
            using (var response = await client.GetAsync("/healthz"))
                response.EnsureSuccessStatusCode();
            var first = sw.Elapsed.TotalMilliseconds;
            using (var response = await client.GetAsync("/"))
                _ = response.StatusCode;
            var page = sw.Elapsed.TotalMilliseconds;
            site.Dispose();
            var done = sw.Elapsed.TotalMilliseconds;
            rows.Add([rent, host - rent, first - host, page - first, done - page, done]);
        }
        foreach (var h in SiteFactory.ZzHosted.OrderByDescending(h => h.Value).Take(14))
            output.WriteLine($"ZZ hosted {h.Key, -40} {h.Value / 40, 7:0.0} ms per start");
        output.WriteLine($"ZZ hosted total {SiteFactory.ZzHosted.Values.Sum() / 40, 7:0.0} ms per start, {SiteFactory.ZzHosted.Count} services");
        var zzp = Path.Combine(Path.GetTempPath(), "zzp.txt");
        if (File.Exists(zzp))
        {
            var starts = File.ReadAllLines(zzp)
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=')).Where(kv => kv.Length == 2).ToList())
                .Where(l => l.Count == 17)
                .ToList();
            var phaseNames = starts[0].Select(kv => kv[0]).ToArray();
            var deltas = starts
                .Select(l => l.Select(kv => double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture)).ToArray())
                .Select(v => v.Select((x, i) => i == 0 ? x : x - v[i - 1]).ToArray())
                .ToList();
            Print("program phases (every site start in this shard so far)", phaseNames, deltas);
        }
        Print("site", ["rent db", "host start", "first /healthz", "home page", "dispose", "total"], rows.Skip(5).ToList());
        Print(
            "dispose",
            ["find limiters", "base.Dispose", "limiters+providers", "ClearAllPools", "db return"],
            SiteFactory.ZzTimes.ToList()
        );
        Print(
            "reset",
            ["open", "table names+objects", "show create loop", "execute batch", "tables", "seeded tables", "counter sql chars"],
            TestDatabases.ZzReset.ToList()
        );
    }

    private void Print(string title, string[] names, List<double[]> rows)
    {
        output.WriteLine($"ZZ {title}: {rows.Count} samples");
        for (var c = 0; c < names.Length; c++)
        {
            var sorted = rows.Select(r => r[c]).OrderBy(v => v).ToList();
            output.WriteLine(
                $"ZZ   {names[c], -22} median {sorted[sorted.Count / 2], 7:0.0}   p10 {sorted[sorted.Count / 10], 7:0.0}   p90 {sorted[sorted.Count * 9 / 10], 7:0.0}   mean {sorted.Average(), 7:0.0}"
            );
        }
    }
}
