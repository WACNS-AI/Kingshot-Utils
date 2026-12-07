using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Kingshot_Utils.Tests.Infrastructure.ShardedTestFramework", "Kingshot-Utils.Tests")]

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Lets CI split one test run over several machines. With TEST_SHARD_COUNT=N and TEST_SHARD_INDEX=i (0-based) set, a run
/// executes only the test classes of shard i; with neither set (Rider, a plain dotnet test) every test runs, as before.
/// <para>
/// Whole classes go to one shard, so a class's fixtures and its order are as they were. The split depends only on the test
/// classes and how many test methods each declares (never on theory data, which may differ between processes): classes are
/// sorted by method count, largest first, then by name, and each goes to the shard holding the fewest methods so far. Every
/// shard computes the same split, so every class runs in exactly one shard; the workflow's test job checks that against the
/// discovered test list. When TEST_SHARD_PLAN names a file, the split is written there (class, tab, shard).
/// </para>
/// </summary>
public sealed class ShardedTestFramework(IMessageSink messageSink) : XunitTestFramework(messageSink)
{
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new ShardedExecutor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class ShardedExecutor(
        AssemblyName assemblyName,
        ISourceInformationProvider sourceInformationProvider,
        IMessageSink diagnosticMessageSink
    ) : XunitTestFrameworkExecutor(assemblyName, sourceInformationProvider, diagnosticMessageSink)
    {
        protected override void RunTestCases(
            IEnumerable<IXunitTestCase> testCases,
            IMessageSink executionMessageSink,
            ITestFrameworkExecutionOptions executionOptions
        )
        {
            var shard = TestShards.FromEnvironment();
            if (shard is null)
            {
                base.RunTestCases(testCases, executionMessageSink, executionOptions);
                return;
            }

            var plan = TestShards.Plan(AssemblyInfo, shard.Value.Count);
            var plannedPath = Environment.GetEnvironmentVariable("TEST_SHARD_PLAN");
            if (!string.IsNullOrWhiteSpace(plannedPath))
                File.WriteAllLines(plannedPath, plan.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}\t{p.Value}"));

            var mine = testCases.Where(tc => ShardOf(plan, tc) == shard.Value.Index).ToList();
            base.RunTestCases(mine, executionMessageSink, executionOptions);
        }

        private static int ShardOf(IReadOnlyDictionary<string, int> plan, IXunitTestCase testCase)
        {
            var name = testCase.TestMethod.TestClass.Class.Name;
            return plan.TryGetValue(name, out var shard)
                ? shard
                : throw new InvalidOperationException($"Test class {name} is missing from the shard plan.");
        }
    }
}

internal static class TestShards
{
    public static (int Index, int Count)? FromEnvironment()
    {
        var count = Environment.GetEnvironmentVariable("TEST_SHARD_COUNT");
        var index = Environment.GetEnvironmentVariable("TEST_SHARD_INDEX");
        if (string.IsNullOrWhiteSpace(count) && string.IsNullOrWhiteSpace(index))
            return null;
        if (!int.TryParse(count, out var n) || !int.TryParse(index, out var i) || n < 1 || i < 0 || i >= n)
            throw new InvalidOperationException($"TEST_SHARD_COUNT={count} and TEST_SHARD_INDEX={index} do not name a shard.");
        return (i, n);
    }

    /// <summary>Every class that declares or inherits a test method, mapped to its shard.</summary>
    public static Dictionary<string, int> Plan(IAssemblyInfo assembly, int shardCount)
    {
        var classes = assembly
            .GetTypes(includePrivateTypes: false)
            .Where(t => !t.IsAbstract || t.IsSealed) // static classes are abstract and sealed; xunit skips plain abstract ones
            .Select(t => (Name: t.Name, Methods: t.GetMethods(includePrivateMethods: false).Count(IsTest)))
            .Where(c => c.Methods > 0)
            .OrderByDescending(c => c.Methods)
            .ThenBy(c => c.Name, StringComparer.Ordinal);

        var load = new int[shardCount];
        var plan = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, methods) in classes)
        {
            var target = Array.IndexOf(load, load.Min());
            plan[name] = target;
            load[target] += methods;
        }

        return plan;
    }

    private static bool IsTest(IMethodInfo method) => method.GetCustomAttributes(typeof(FactAttribute)).Any();
}
