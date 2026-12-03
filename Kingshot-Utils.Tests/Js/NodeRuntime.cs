namespace Kingshot_Utils.Tests.Js;

internal enum NodeDecision
{
    Run,
    Skip,
    Fail,
}

/// <summary>
/// Finds Node.js for the script tests. Without Node a developer's machine skips those tests, but CI fails them:
/// a CI runner that lost Node would otherwise pass without running a single script.
/// </summary>
internal static class NodeRuntime
{
    /// <summary>The Node executable on PATH, looked up once; null when Node is not installed.</summary>
    internal static string? Path { get; } = FindNode();

    internal static NodeDecision Decide(string? nodePath, bool ci) =>
        nodePath is not null ? NodeDecision.Run
        : ci ? NodeDecision.Fail
        : NodeDecision.Skip;

    /// <summary>The Node executable, or a failed test when Node is missing.</summary>
    internal static string Require()
    {
        if (Path is null)
            Assert.Fail("Node.js was not found on PATH; the script tests cannot run.");
        return Path!;
    }

    private static string? FindNode()
    {
        // Not Path.Combine: inside this class the name Path is the property above.
        var names = OperatingSystem.IsWindows() ? new[] { "node.exe" } : new[] { "node" };
        foreach (
            var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(
                System.IO.Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries
            )
        )
        {
            foreach (var n in names)
            {
                var full = System.IO.Path.Combine(dir.Trim(), n);
                if (File.Exists(full))
                    return full;
            }
        }

        return null;
    }
}

/// <summary>A test that runs only where Node.js is installed: skipped locally without it, failed in CI without it.</summary>
public sealed class NodeFactAttribute : FactAttribute
{
    public NodeFactAttribute()
    {
        var ci = Environment.GetEnvironmentVariable("CI") == "true";
        if (NodeRuntime.Decide(NodeRuntime.Path, ci) == NodeDecision.Skip)
            Skip = "Node.js is not installed on this machine; these tests run in CI.";
    }
}
