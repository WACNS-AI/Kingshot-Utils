using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Feeds;

/// <summary>
/// One call of a test read. <see cref="Billed"/> is what today's used requests grew by around the call, null when not known.
/// Field names are as on the wire, with their path (<c>transfers[].seen_at</c>). <see cref="Rejected"/>: why the feed would not use
/// an answer that was read.
/// </summary>
public sealed record FeedProbeStep(
    string Call,
    MightPulseStatus Status,
    string? ErrorCode,
    int? Billed,
    IReadOnlyList<string> UnknownFields,
    IReadOnlyList<string> MissingFields,
    int? Rows,
    IReadOnlyList<FeedFact> Facts,
    string? Rejected
)
{
    public bool Usable => Status == MightPulseStatus.Ok && Rejected is null;
}

/// <summary>
/// The owner's "Test read" (kingdom feeds spec §3, §8): makes the panel's calls, live, also while the feed is off. It saves nothing:
/// a refresh of a Transient resource is neither stored nor kept in memory, and no feed store is touched.
/// </summary>
public sealed class FeedProbe(IMightPulseRefresher refresher, ApiKeyUsageService usage, ILogger<FeedProbe>? logger = null)
{
    public async Task<IReadOnlyList<FeedProbeStep>> RunAsync(IFeedPanel panel, CancellationToken ct)
    {
        var done = new List<FeedProbeAnswer>();
        var steps = new List<FeedProbeStep>();
        while (true)
        {
            MightPulseResource? resource;
            try
            {
                resource = await panel.NextProbeAsync(done, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (done.Count > 0 && !ct.IsCancellationRequested) // the calls already made are billed: show them
            {
                logger?.LogWarning(ex, "The test read of {Feed} stopped after {Calls} calls", panel.Key, done.Count);
                break;
            }

            if (resource is null)
                break;

            var before = await UsageAsync(ct).ConfigureAwait(false);
            MightPulseResult<object> result;
            try
            {
                using var source = ApiCallSource.Use(ApiCallSource.Admin);
                result = await refresher.RefreshAsync(resource, CallPriority.Interactive, null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) // a timed-out call is a cancellation too
            {
                logger?.LogWarning(ex, "The test read of {ResourceKey} failed", resource.Key);
                result = new MightPulseResult<object>(MightPulseStatus.Unavailable, ErrorCode: "error", ResourceKey: resource.Key);
            }

            var billed = Billed(before, await UsageAsync(ct).ConfigureAwait(false));
            var answer = new FeedProbeAnswer(resource, result);
            done.Add(answer);
            var understood = result is { Status: MightPulseStatus.Ok, Value: not null };
            var (unknown, missing, rows) = understood ? Read(result.Value) : ([], [], null);
            var rejected = understood ? panel.Reject(answer) : null;
            var facts = understood && rejected is null ? panel.ProbeFacts(answer) : [];
            steps.Add(
                new FeedProbeStep(resource.Key, result.Status, result.ErrorCode, billed, unknown, missing, rows, facts, rejected)
            );
        }

        return steps;
    }

    private async Task<ApiKeyUsageSummary?> UsageAsync(CancellationToken ct)
    {
        try
        {
            return await usage.GetAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Reading the API usage for a test read failed");
            return null;
        }
    }

    /// <summary>
    /// The sum over all accounts of what today's used requests grew by. Null unless every account answered both reads and none
    /// went down (the day rolled over).
    /// </summary>
    internal static int? Billed(ApiKeyUsageSummary? before, ApiKeyUsageSummary? after)
    {
        if (before is null || after is null)
            return null;

        // An account answered when any of its keys did.
        static Dictionary<string, int?> Accounts(ApiKeyUsageSummary s) =>
            s.Keys
                .GroupBy(k => k.AccountGroup, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Max(k => k.Usage?.Daily?.Used), StringComparer.OrdinalIgnoreCase);

        var first = Accounts(before);
        var second = Accounts(after);
        if (first.Count == 0 || first.Count != second.Count)
            return null;

        var sum = 0;
        foreach (var (account, used) in first)
        {
            if (used is not { } from || !second.TryGetValue(account, out var now) || now is not { } to || to < from)
                return null;
            sum += to - from;
        }

        return sum;
    }

    /// <summary>
    /// The fields of an understood answer: those its records do not name, those null on every row, and the rows of its lists
    /// (null when it sent none). The children of an empty list or a null object are not listed.
    /// </summary>
    internal static (IReadOnlyList<string> Unknown, IReadOnlyList<string> Missing, int? Rows) Read(object? answer)
    {
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        int? rows = null;
        if (answer is not null)
        {
            Walk(answer.GetType(), [answer], "", unknown, missing);
            foreach (var property in answer.GetType().GetProperties())
            {
                if (RecordOf(property.PropertyType) is { IsList: true } && property.GetValue(answer) is ICollection list)
                    rows = (rows ?? 0) + list.Count;
            }
        }

        return ([.. unknown], missing, rows);
    }

    private static void Walk(Type type, IReadOnlyList<object> rows, string path, SortedSet<string> unknown, List<string> missing)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var values = rows.Select(property.GetValue).OfType<object>().ToList();
            if (property.IsDefined(typeof(JsonExtensionDataAttribute)))
            {
                foreach (var extra in values.OfType<IDictionary>())
                {
                    foreach (var key in extra.Keys)
                        unknown.Add(path + key);
                }

                continue;
            }

            var name =
                path
                + (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                    ?? MightPulseJson.Options.PropertyNamingPolicy!.ConvertName(property.Name));
            if (values.Count == 0)
            {
                missing.Add(name);
                continue;
            }

            if (RecordOf(property.PropertyType) is not { } record)
                continue;
            List<object> children = record.IsList ? [.. values.OfType<IEnumerable>().SelectMany(v => v.Cast<object?>()).OfType<object>()] : values;
            if (children.Count > 0)
                Walk(record.Type, children, name + (record.IsList ? "[]." : "."), unknown, missing);
        }
    }

    /// <summary>The answer record a property holds, on its own or as a list; null for a plain value.</summary>
    private static (Type Type, bool IsList)? RecordOf(Type type)
    {
        static bool IsRecord(Type t) => t.IsClass && t != typeof(string) && t.Namespace == typeof(Kingshot_Utils.MightPulse.Dtos.UsageDto).Namespace;

        if (IsRecord(type))
            return (type, false);
        return type.IsGenericType && type.GetGenericArguments() is [var item] && IsRecord(item) ? (item, true) : null;
    }
}
