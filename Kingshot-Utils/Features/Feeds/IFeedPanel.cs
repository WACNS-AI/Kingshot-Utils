using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Feeds;

/// <summary>One line of a feed's admin panel: the resource key of its name and the value, already worded for the request's language.</summary>
public sealed record FeedFact(string LabelKey, string Value);

/// <summary>A call a test read has made, with its answer.</summary>
public sealed record FeedProbeAnswer(MightPulseResource Resource, MightPulseResult<object> Result);

/// <summary>
/// What one feed shows on Admin &gt; Data sources &gt; Kingdom feeds (kingdom feeds spec §3), and what its test read asks. One per feed,
/// registered as <see cref="IFeedPanel"/>.
/// </summary>
public interface IFeedPanel
{
    /// <summary>The feed's name in addresses; also its settings group and its panel's anchor.</summary>
    string Key { get; }

    string TitleKey { get; }

    string JobName { get; }

    /// <summary>The call log's sources of the feed's job and page loads.</summary>
    IReadOnlyList<string> SourceTags { get; }

    /// <summary>The feed's state, from stored data and the job's status row only: never a call to the source.</summary>
    Task<IReadOnlyList<FeedFact>> FactsAsync(CancellationToken ct);

    /// <summary>The next call of a test read, after <paramref name="done"/>; null when there is none.</summary>
    Task<MightPulseResource?> NextProbeAsync(IReadOnlyList<FeedProbeAnswer> done, CancellationToken ct);

    /// <summary>What an understood answer says beyond its fields. Counts and months only, never a player's name.</summary>
    IReadOnlyList<FeedFact> ProbeFacts(FeedProbeAnswer answer);
}
