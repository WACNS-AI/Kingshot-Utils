namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Tests that measure wall-clock time limits. They run on their own, after the parallel tests: on a busy 2-core CI
/// runner, other test sites hammering MySQL can make even opening a connection take seconds, which no per-query
/// headroom covers.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingSensitive
{
    public const string Name = "Timing-sensitive";
}
