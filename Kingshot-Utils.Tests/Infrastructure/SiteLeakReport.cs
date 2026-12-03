using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Xunit.Sdk;

[assembly: Kingshot_Utils.Tests.Infrastructure.DisposeLeftoverSites]

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Tracks every test site from creation to disposal. A site a test creates and never disposes keeps its whole host (services,
/// background loops, threads) alive for the rest of the run; over a full run that grew the test process to 7 GB and about 1,000
/// threads on an 8 GB CI runner, which then swapped, froze both running tests for minutes at a time and failed a random one.
/// <see cref="DisposeLeftoverSitesAttribute"/> closes a test class's leftovers after each of its tests. When the environment
/// variable SITE_LEAK_REPORT names a file, what is still open is written there, grouped by the code that created it.
/// </summary>
internal static class SiteLeakReport
{
    private sealed record Entry(Type? Owner, string Origin);

    private static readonly string? Path = Environment.GetEnvironmentVariable("SITE_LEAK_REPORT");
    private static readonly ConcurrentDictionary<SiteFactory, Entry> Open = new(ReferenceEqualityComparer.Instance);
    private static readonly Lock WriteLock = new();
    private static int _created;
    private static int _closedForTests;

    public static void Created(SiteFactory site)
    {
        Open[site] = Describe();
        if (Interlocked.Increment(ref _created) % 100 == 0)
            Write();
    }

    public static void Disposed(SiteFactory site) => Open.TryRemove(site, out _);

    /// <summary>Disposes the sites code in <paramref name="testClass"/> created and left open.</summary>
    public static void DisposeLeftBy(Type testClass)
    {
        foreach (var (site, entry) in Open)
        {
            if (entry.Owner != testClass)
                continue;
            Interlocked.Increment(ref _closedForTests);
            try
            {
                site.Dispose();
            }
            catch (Exception)
            {
                // A site that fails to shut down must not fail the test that happened to run before it.
                Open.TryRemove(site, out _);
            }
        }
    }

    /// <summary>
    /// Who asked for the site. The owner is the test class furthest up the stack, and only when the site cannot outlive one test:
    /// a site made in a static constructor is shared by the class's tests, and one xunit makes as a fixture has no test frame at
    /// all (xunit disposes those itself).
    /// </summary>
    private static Entry Describe()
    {
        var methods = new StackTrace(2, false)
            .GetFrames()
            .Select(f => f.GetMethod())
            .Where(m =>
                m?.DeclaringType?.FullName is { } n
                && n.StartsWith("Kingshot_Utils.Tests.", StringComparison.Ordinal)
                && !n.StartsWith("Kingshot_Utils.Tests.Infrastructure.", StringComparison.Ordinal)
            )
            .Select(m => m!)
            .ToList();
        if (methods.Count == 0)
            return new Entry(null, "(no test code on the stack: a fixture)");

        var origin = string.Join(" <- ", methods.Take(2).Select(m => $"{Short(m.DeclaringType!)}.{m.Name}"));
        var shared = methods.Any(m => m is ConstructorInfo { IsStatic: true });
        return new Entry(shared ? null : TopLevel(methods[^1].DeclaringType!), shared ? origin + " (static)" : origin);
    }

    private static Type TopLevel(Type type)
    {
        while (type.DeclaringType is { } outer)
            type = outer;
        return type;
    }

    private static string Short(Type type) => type.FullName!.Replace("Kingshot_Utils.Tests.", "", StringComparison.Ordinal);

    private static void Write()
    {
        if (Path is null)
            return;
        var open = Open.Values.ToList();
        var lines = open.GroupBy(e => e.Origin).OrderByDescending(g => g.Count()).Select(g => $"{g.Count(), 5}  {g.Key}");
        var head = $"sites created: {_created}, closed for a test that left them: {_closedForTests}, open now: {open.Count}";
        lock (WriteLock)
        {
            File.WriteAllLines(Path, new[] { head }.Concat(lines));
        }
    }
}

/// <summary>After every test, closes the sites its class created and did not dispose. Applied to the whole test assembly.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method)]
public sealed class DisposeLeftoverSitesAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest)
    {
        foreach (var type in new[] { methodUnderTest.ReflectedType, methodUnderTest.DeclaringType }.Distinct())
        {
            if (type is not null)
                SiteLeakReport.DisposeLeftBy(type);
        }
    }
}
