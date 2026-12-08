using System.Globalization;
using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Kingshot_Utils.Tests.Infrastructure.ShardedTestFramework", "Kingshot-Utils.Tests")]

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Lets CI split one test run over several machines. With TEST_SHARD_COUNT=N and TEST_SHARD_INDEX=i (0-based) set, a run
/// executes only the test classes of shard i; with neither set (Rider, a plain dotnet test) every test runs, as before.
/// The browser journeys use it too (their assembly names this class as its test framework).
/// <para>
/// Whole classes go to one shard, so a class's fixtures and its order are as they were. Every shard computes the same split
/// from the same inputs, the test classes and &lt;assembly name&gt;.shard-weights.txt beside the test assembly, so every class runs in
/// exactly one shard; the workflow's test job checks that against the discovered test list. When TEST_SHARD_PLAN names a
/// file, the split is written there (class, tab, shard).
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
        // What xunit's own executor does (an assembly runner over the cases), with this executor's runner and shard filter.
        protected override async void RunTestCases(
            IEnumerable<IXunitTestCase> testCases,
            IMessageSink executionMessageSink,
            ITestFrameworkExecutionOptions executionOptions
        )
        {
            using var runner = new CleaningAssemblyRunner(
                TestAssembly,
                MineOf(testCases, executionOptions),
                DiagnosticMessageSink,
                executionMessageSink,
                executionOptions
            );
            await runner.RunAsync();
        }

        private IEnumerable<IXunitTestCase> MineOf(IEnumerable<IXunitTestCase> testCases, ITestFrameworkExecutionOptions executionOptions)
        {
            var shard = TestShards.FromEnvironment();
            if (shard is null)
                return testCases;

            var threads = executionOptions.MaxParallelThreadsOrDefault();
            var plan = TestShards.Plan(AssemblyInfo, shard.Value.Count, threads > 0 ? threads : Environment.ProcessorCount);
            var plannedPath = Environment.GetEnvironmentVariable("TEST_SHARD_PLAN");
            if (!string.IsNullOrWhiteSpace(plannedPath))
                File.WriteAllLines(plannedPath, plan.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}\t{p.Value}"));

            return testCases.Where(tc => ShardOf(plan, tc) == shard.Value.Index).ToList();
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

/// <summary>Runs <see cref="TestRunCleanup"/> after the last test, before the run reports that the assembly has finished.</summary>
internal sealed class CleaningAssemblyRunner(
    ITestAssembly testAssembly,
    IEnumerable<IXunitTestCase> testCases,
    IMessageSink diagnosticMessageSink,
    IMessageSink executionMessageSink,
    ITestFrameworkExecutionOptions executionOptions
) : XunitTestAssemblyRunner(testAssembly, testCases, diagnosticMessageSink, executionMessageSink, executionOptions)
{
    protected override async Task BeforeTestAssemblyFinishedAsync()
    {
        await Aggregator.RunAsync(TestRunCleanup.RunAsync);
        await base.BeforeTestAssemblyFinishedAsync();
    }
}

/// <summary>
/// What a test run closes once every test is done: things shared by the whole run, such as the browser journeys' browser and
/// sites, which no single class or collection owns. A failure here reports as a cleanup failure of the run.
/// </summary>
public static class TestRunCleanup
{
    private static readonly Lock Gate = new();
    private static readonly List<Func<Task>> Actions = [];

    public static void Register(Func<Task> action)
    {
        lock (Gate)
            Actions.Add(action);
    }

    /// <summary>Runs every registered action, the last registered first, each even when an earlier one failed.</summary>
    internal static async Task RunAsync()
    {
        Func<Task>[] actions;
        lock (Gate)
        {
            actions = [.. Actions];
            Actions.Clear();
        }

        var errors = new List<Exception>();
        foreach (var action in actions.Reverse())
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        if (errors.Count > 0)
            throw new AggregateException(errors);
    }
}

/// <summary>
/// The split. Each class weighs its seconds in &lt;assembly name&gt;.shard-weights.txt (class, tab, seconds: the time its tests took in a
/// CI run; scripts/ci/test-shard-weights.py writes it from test results), or, for a class not in the file, its number of
/// test methods times the file's average seconds per method. A class in a collection that runs apart from the others
/// (DisableParallelization) counts once per parallel thread (xUnit's MaxParallelThreads), since nothing runs beside it: it holds
/// every thread of the shard for as long as it runs, where other classes share them. Heaviest first (ties by name), each class goes to the
/// shard with the least weight so far. The weights only balance the shards: a stale or missing file still runs every test.
/// </summary>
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
    public static Dictionary<string, int> Plan(IAssemblyInfo assembly, int shardCount, int threads)
    {
        var classes = assembly
            .GetTypes(includePrivateTypes: false)
            .Where(t => !t.IsAbstract || t.IsSealed) // the same test classes xunit's discovery takes
            .Select(t => (Type: t, Methods: t.GetMethods(includePrivateMethods: false).Count(IsTest)))
            .Where(c => c.Methods > 0)
            .ToList();

        var known = ReadWeights(
            Path.Combine(Path.GetDirectoryName(assembly.AssemblyPath) ?? "", $"{new AssemblyName(assembly.Name).Name}.shard-weights.txt")
        );
        var knownClasses = classes.Where(c => known.ContainsKey(c.Type.Name)).ToList();
        var perMethod = knownClasses.Sum(c => c.Methods) is var methods and > 0 ? knownClasses.Sum(c => known[c.Type.Name]) / methods : 1.0;
        var serial = SerialCollections(assembly);

        var weighted = classes
            .Select(c =>
            {
                var weight = known.TryGetValue(c.Type.Name, out var seconds) ? seconds : c.Methods * perMethod;
                return (c.Type.Name, Weight: Math.Max(weight, 0.001) * (InCollection(c.Type, serial) ? Math.Max(threads, 1) : 1));
            })
            .OrderByDescending(c => c.Weight)
            .ThenBy(c => c.Name, StringComparer.Ordinal);

        var load = new double[shardCount];
        var plan = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, weight) in weighted)
        {
            var target = Array.IndexOf(load, load.Min());
            plan[name] = target;
            load[target] += weight;
        }

        return plan;
    }

    private static Dictionary<string, double> ReadWeights(string path)
    {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return weights;
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                weights[parts[0]] = seconds;
        }

        return weights;
    }

    /// <summary>Names of the collections declared with DisableParallelization.</summary>
    private static HashSet<string> SerialCollections(IAssemblyInfo assembly) =>
        assembly
            .GetTypes(includePrivateTypes: true)
            .SelectMany(t => t.GetCustomAttributes(typeof(CollectionDefinitionAttribute)))
            .Where(a => a.GetNamedArgument<bool>(nameof(CollectionDefinitionAttribute.DisableParallelization)))
            .Select(a => a.GetConstructorArguments().FirstOrDefault() as string)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    private static bool InCollection(ITypeInfo type, HashSet<string> serial) =>
        type.GetCustomAttributes(typeof(CollectionAttribute))
            .Any(a => a.GetConstructorArguments().FirstOrDefault() is string name && serial.Contains(name));

    private static bool IsTest(IMethodInfo method) => method.GetCustomAttributes(typeof(FactAttribute)).Any();
}
