using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// The home alliance at a glance. <see cref="Kills"/> is the roster's kills summed (null when none is known).
/// <see cref="PowerGain7d"/> comes from the site's own history (the API has no alliance growth); null without a 7-day baseline.
/// </summary>
public sealed record AllianceSummaryVm(
    int Kid,
    string Tag,
    string? Name,
    long? Power,
    int? PowerRank,
    long? Kills,
    int? MemberCount,
    int ColourIndex,
    long? PowerGain7d = null
)
{
    /// <summary>The alliance's permanent id, which its history follows.</summary>
    public long? Aid { get; init; }

    /// <summary>The game's member limit for an alliance; the members bar is drawn against it.</summary>
    public const int MemberCap = 100;
}

/// <summary>
/// The signed-in player's own governor ("Your player", never verified). Values the API or history does not have are null
/// and render as not available. <see cref="GiftCodesToRedeem"/> counts active codes the site has not redeemed for them.
/// </summary>
public sealed record YouVm(string GovernorId)
{
    public long? Uid { get; init; }
    public string? Name { get; init; }
    public string? AvatarUrl { get; init; }
    public long? Kid { get; init; }
    public string? AllianceTag { get; init; }
    public long? Power { get; init; }
    public int? PowerRank { get; init; }
    public long? PowerChange7d { get; init; }
    public int? GiftCodesToRedeem { get; init; }

    public static YouVm From(string governorId, Players.PlayerProfileVm p) =>
        new(governorId)
        {
            Uid = p.Uid,
            Name = p.NickName,
            AvatarUrl = p.AvatarUrl,
            Kid = p.Kid,
            AllianceTag = p.Alliance?.Tag,
            Power = p.Power,
            PowerRank = p.Ranks.FirstOrDefault(r => r.BoardSlug == "personal_power")?.KingdomRank,
        };
}

/// <summary>The home kingdom at a glance.</summary>
public sealed record KingdomSummaryVm(int Kid, string? Name, long? Power, int? PowerRank, long? PlayerCount, long? PowerGain7d);

/// <summary>One upcoming event. Times are UTC ISO-8601 with Z.</summary>
public sealed record EventItemVm(string Name, string? Category, string BeginIso, string? EndIso);

/// <summary>
/// The home dashboard. Each section is its own <see cref="PageResult{T}"/>, so one failing call shows its own
/// problem without hiding the others. A section is null when it was not asked for (not configured, or no alliance tag).
/// </summary>
public sealed record HomeVm(
    bool Configured,
    int? Kid,
    string? Tag,
    PageResult<AllianceSummaryVm>? Alliance,
    PageResult<KingdomSummaryVm>? Kingdom,
    PageResult<KvkVm>? Kvk,
    PageResult<IReadOnlyList<EventItemVm>>? Events,
    bool Personal = false
)
{
    public static HomeVm NotConfigured { get; } = new(false, null, null, null, null, null, null);

    /// <summary>The signed-in player's own governor; null when they are signed out or have not linked one.</summary>
    public PageResult<YouVm>? You { get; init; }

    /// <summary>The next events (at most <see cref="UpcomingEvents.Take"/>), empty when the events call failed.</summary>
    public IReadOnlyList<EventItemVm> UpcomingEvents => Events?.Model ?? [];

    /// <summary>
    /// Seconds for <c>&lt;meta name="retry-after"&gt;</c>: the shortest wait of any Pending section (KvK scores
    /// included), else five minutes during a live prep day, else null.
    /// </summary>
    public int? RetryAfterSeconds
    {
        get
        {
            var pending = new int?[]
            {
                Pending(Alliance),
                Pending(Kingdom),
                Pending(Events),
                Kvk is { } k && (k.Status == MightPulseStatus.Pending || k.Model is { ScoresPending: true }) ? k.RetryAfterSeconds : null,
            }
                .Where(s => s is not null)
                .ToList();
            if (pending.Count > 0)
                return pending.Min();
            return KvkRefresh.Seconds(Kvk);
        }
    }

    private static int? Pending<T>(PageResult<T>? p) => p?.Status == MightPulseStatus.Pending ? p.RetryAfterSeconds : null;
}

/// <summary>Picks the next events of a kingdom from its categories.</summary>
public static class UpcomingEvents
{
    public const int Take = 5;

    /// <summary>Events starting at or after <paramref name="now"/>, soonest first, at most <paramref name="take"/>. Events without a start time are skipped.</summary>
    public static IReadOnlyList<EventItemVm> Select(EventsVm events, DateTimeOffset now, int take = Take) =>
        events
            .Categories.SelectMany(c => c.Events.Select(e => (Category: c.Name, Event: e)))
            .Select(x => (x.Category, x.Event, Begin: Parse(x.Event.BeginIso)))
            .Where(x => x.Begin is { } b && b >= now)
            .OrderBy(x => x.Begin)
            .ThenBy(x => x.Event.Name, StringComparer.Ordinal)
            .DistinctBy(x => (x.Event.Name, x.Begin))
            .Take(take)
            .Select(x => new EventItemVm(
                x.Event.Name,
                string.IsNullOrWhiteSpace(x.Category) ? null : x.Category,
                x.Event.BeginIso!,
                x.Event.EndIso
            ))
            .ToList();

    internal static DateTimeOffset? Parse(string? iso) =>
        DateTimeOffset.TryParse(
            iso,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var t
        )
            ? t
            : null;
}
