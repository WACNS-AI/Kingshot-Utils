using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Counts test sites that were created and never disposed, by the test code that created them. A site left running keeps its
/// whole host (services, background loops, threads) alive for the rest of the run; enough of them and the test process outgrows
/// the CI runner's memory. Only active when the environment variable SITE_LEAK_REPORT names a file to write at process exit.
/// </summary>
internal static class SiteLeakReport
{
    private static readonly string? Path = Environment.GetEnvironmentVariable("SITE_LEAK_REPORT");
    private static readonly ConcurrentDictionary<int, string> Open = new();
    private static int _created;

    static SiteLeakReport()
    {
        if (Path is not null)
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Write();
    }

    public static void Created(SiteFactory site)
    {
        if (Path is null)
            return;
        Interlocked.Increment(ref _created);
        Open[RuntimeHelpers.GetHashCode(site)] = Origin();
    }

    public static void Disposed(SiteFactory site)
    {
        if (Path is not null)
            Open.TryRemove(RuntimeHelpers.GetHashCode(site), out _);
    }

    /// <summary>The first two test frames outside this folder: who asked for the site.</summary>
    private static string Origin()
    {
        var frames = new StackTrace(2, false)
            .GetFrames()
            .Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType?.FullName is { } n
                && n.StartsWith("Kingshot_Utils.Tests.", StringComparison.Ordinal)
                && !n.StartsWith("Kingshot_Utils.Tests.Infrastructure.", StringComparison.Ordinal))
            .Take(2)
            .Select(m => $"{m!.DeclaringType!.FullName!.Replace("Kingshot_Utils.Tests.", "")}.{m.Name}");
        var origin = string.Join(" <- ", frames);
        return origin.Length == 0 ? "(unknown)" : origin;
    }

    private static void Write()
    {
        var lines = Open.Values.GroupBy(o => o).OrderByDescending(g => g.Count()).Select(g => $"{g.Count(), 5}  {g.Key}");
        File.WriteAllLines(Path!, new[] { $"sites created: {_created}, never disposed: {Open.Count}" }.Concat(lines));
    }
}
