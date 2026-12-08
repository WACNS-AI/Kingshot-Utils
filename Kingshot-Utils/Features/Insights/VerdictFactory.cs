namespace Kingshot_Utils.Features.Insights;

/// <summary>The one place a <see cref="Verdict"/> is made, so every builder (the engine, S5's KvK builder) produces the same shape.</summary>
public static class VerdictFactory
{
    private static readonly IReadOnlyDictionary<string, object?> NoArgs = new Dictionary<string, object?>();

    /// <summary>
    /// <paramref name="textKey"/> is a resource key; <paramref name="args"/> are typed values the view formats in the visitor's culture
    /// (null becomes an empty dictionary). <paramref name="id"/> must be unique within one list: it is the stable sort tie-break.
    /// </summary>
    public static Verdict Create(
        string id,
        VerdictSeverity severity,
        string textKey,
        IReadOnlyDictionary<string, object?>? args = null,
        int priority = 50,
        string? metric = null
    ) => new(id, severity, textKey, args ?? NoArgs, priority, metric);

    /// <summary>The top <paramref name="max"/> candidates: priority first, then id, so the order never flickers.</summary>
    public static IReadOnlyList<Verdict> Top(IEnumerable<Verdict> candidates, int max) =>
        candidates.OrderByDescending(v => v.Priority).ThenBy(v => v.Id, StringComparer.Ordinal).Take(Math.Max(0, max)).ToList();
}
