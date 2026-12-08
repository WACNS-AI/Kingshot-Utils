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
            using (var response = await client.GetAsync("/"))
                _ = response.StatusCode;
            var again = sw.Elapsed.TotalMilliseconds;
            site.Dispose();
            var done = sw.Elapsed.TotalMilliseconds;
            rows.Add([rent, host - rent, first - host, page - first, again - page, done - again, done]);
        }
        foreach (var h in SiteFactory.ZzHosted.OrderByDescending(h => h.Value).Take(14))
            output.WriteLine($"ZZ hosted {h.Key, -40} {h.Value / SiteFactory.ZzTimes.Count, 7:0.0} ms per start");
        output.WriteLine($"ZZ hosted total {SiteFactory.ZzHosted.Values.Sum() / SiteFactory.ZzTimes.Count, 7:0.0} ms per start, {SiteFactory.ZzHosted.Count} services");
        var zzp = Path.Combine(Path.GetTempPath(), "zzp.txt");
        if (File.Exists(zzp))
        {
            var starts = File.ReadAllLines(zzp)
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=')).Where(kv => kv.Length == 2).ToList())
                .Where(l => l.Count == 18)
                .ToList();
            var phaseNames = starts[0].Select(kv => kv[0]).ToArray();
            var deltas = starts
                .Select(l => l.Select(kv => double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture)).ToArray())
                .Select(v => v.Select((x, i) => i == 0 ? x : x - v[i - 1]).ToArray())
                .ToList();
            Print("program phases (every site start in this shard so far)", phaseNames, deltas);
        }
        var zzProc = Process.GetCurrentProcess();
        var zzUp = (DateTime.Now - zzProc.StartTime).TotalSeconds;
        output.WriteLine(
            $"ZZ process: up {zzUp:0} s, cpu {zzProc.TotalProcessorTime.TotalSeconds:0} s ({zzProc.TotalProcessorTime.TotalSeconds / zzUp / Environment.ProcessorCount:P0} of {Environment.ProcessorCount} cores), "
                + $"gc pause {GC.GetTotalPauseDuration().TotalSeconds:0.0} s, gen0 {GC.CollectionCount(0)}, gen1 {GC.CollectionCount(1)}, gen2 {GC.CollectionCount(2)}, "
                + $"server gc {System.Runtime.GCSettings.IsServerGC}, allocated {GC.GetTotalAllocatedBytes() / 1e9:0.0} GB, working set {zzProc.WorkingSet64 / 1e6:0} MB, sites so far {SiteFactory.ZzTimes.Count}"
        );
        Print("site", ["rent db", "host start", "first /healthz", "home page", "home page again", "dispose", "total"], rows.Skip(5).ToList());
        Print(
            "dispose",
            ["find limiters", "base.Dispose", "limiters+providers", "ClearAllPools", "db return"],
            SiteFactory.ZzTimes.ToList()
        );
        Print(
            "reset",
            ["open", "table names+objects", "show create loop", "deletes (+fulltext rebuilds)", "seed inserts", "counter alters", "fulltext rebuilds (count)", "alters (count)"],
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
