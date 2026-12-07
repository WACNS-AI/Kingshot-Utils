using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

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

    /// <summary>The alliance member limit the members bar is drawn against (the <c>home.alliance_member_cap</c> setting).</summary>
    public int MemberCap { get; init; } = HomeSettings.AllianceMemberCap.DefaultOf();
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

    public static YouVm From(string governorId, Players.PlayerProfileVm p, string? powerBoardSlug = null) =>
        new(governorId)
        {
            Uid = p.Uid,
            Name = p.NickName,
            AvatarUrl = p.AvatarUrl,
            Kid = p.Kid,
            AllianceTag = p.Alliance?.Tag,
            Power = p.Power,
            PowerRank = p.Ranks.FirstOrDefault(r => r.BoardSlug == (powerBoardSlug ?? KingdomSettings.PowerBoardSlug.DefaultOf()))?.KingdomRank,
        };
}

/// <summary>The home kingdom at a glance.</summary>
public sealed record KingdomSummaryVm(int Kid, string? Name, long? Power, int? PowerRank, long? PlayerCount, long? PowerGain7d);

/// <summary>
/// The gift card on Home: how many codes are active and the newest one, plus what the signed-in visitor can do about it.
/// <see cref="GovernorName"/> and <see cref="ToRedeem"/> come from the "you" section (<see cref="ToRedeem"/> only when
/// <see cref="Case"/> is <see cref="ClaimCase.Ready"/>). <see cref="ClaimCap"/> is the most codes one claim run sends.
/// </summary>
public sealed record GiftCardVm(long ActiveCount, string? NewestCode, ClaimCase Case, string? GovernorName, int? ToRedeem, int ClaimCap)
{
    /// <summary>The visitor's claim run while it is active or just ended; null otherwise.</summary>
    public GiftCodes.Runs.ClaimRun? Run { get; init; }

    /// <summary>Seconds between the card's checks on an active run (the owner's setting).</summary>
    public int PollSeconds { get; init; }

    /// <summary>What a press that started no run found, from the redirect's whitelisted flag; null otherwise. Shown in place of a run's result.</summary>
    public ClaimAllResult? Notice { get; init; }
}

/// <summary>
/// The Welcome first screen: the newest active gift codes (empty when the list is hidden or the setting is 0), how many are active,
/// the next daily reset and the next scheduled event (null when none or the calendar is hidden).
/// </summary>
public sealed record WelcomeVm(IReadOnlyList<string> Codes, long ActiveCount, DateTime NextResetUtc, string? NextEventName, DateTime? NextEventUtc);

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

    /// <summary>Where the kingdom came from (the player's own, this device's last view, or the site's); null when none is known.</summary>
    public Entry.EntrySource? Source { get; init; }

    /// <summary>The first screen's content when no kingdom is known (<see cref="Configured"/> is false); null otherwise.</summary>
    public WelcomeVm? Welcome { get; init; }

    /// <summary>The signed-in player's own governor; null when they are signed out or have not linked one.</summary>
    public PageResult<YouVm>? You { get; init; }

    /// <summary>The War Room card; null when the home is not configured.</summary>
    public WarRoomVm? WarRoom { get; init; }

    /// <summary>The intel feed rows, newest first; empty when the feed is off or failed.</summary>
    public IReadOnlyList<FeedItemVm> Feed { get; init; } = [];

    /// <summary>The gift card; null when the gift code list is hidden or the gift section failed.</summary>
    public GiftCardVm? Gift { get; init; }

    /// <summary>Whether the visitor may see the game calendar. When false, the War Room keeps only the daily reset.</summary>
    public bool CalendarVisible { get; init; }

    /// <summary>Seconds between reloads during a live KvK prep day (the <c>kvk.live_refresh_seconds</c> setting).</summary>
    public int KvkLiveSeconds { get; init; } = KvkSettings.LiveRefreshSeconds.DefaultOf();

    /// <summary>The next events (at most <c>home.upcoming_events_shown</c>), empty when the events call failed.</summary>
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
            return KvkRefresh.Seconds(Kvk, headToHeadShown: false, liveSeconds: KvkLiveSeconds); // the home page has no head-to-head
        }
    }

    private static int? Pending<T>(PageResult<T>? p) => p?.Status == MightPulseStatus.Pending ? p.RetryAfterSeconds : null;
}

/// <summary>Picks the next events of a kingdom from its categories.</summary>
public static class UpcomingEvents
{
    /// <summary>Events starting at or after <paramref name="now"/>, soonest first, at most <paramref name="take"/> (default: <c>home.upcoming_events_shown</c>). Events without a start time are skipped.</summary>
    public static IReadOnlyList<EventItemVm> Select(EventsVm events, DateTimeOffset now, int? take = null) =>
        events
            .Categories.SelectMany(c => c.Events.Select(e => (Category: c.Name, Event: e)))
            .Select(x => (x.Category, x.Event, Begin: Parse(x.Event.BeginIso)))
            .Where(x => x.Begin is { } b && b >= now)
            .OrderBy(x => x.Begin)
            .ThenBy(x => x.Event.Name, StringComparer.Ordinal)
            .DistinctBy(x => (x.Event.Name, x.Begin))
            .Take(take ?? HomeSettings.UpcomingEventsShown.DefaultOf())
            .Select(x => new EventItemVm(
                x.Event.Name,
                string.IsNullOrWhiteSpace(x.Category) ? null : x.Category,
                x.Event.BeginIso!,
                x.Event.EndIso
            ))
            .ToList();

    public static DateTimeOffset? Parse(string? iso) =>
        DateTimeOffset.TryParse(
            iso,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var t
        )
            ? t
            : null;
}
