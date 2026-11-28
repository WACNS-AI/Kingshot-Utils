using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.History;

/// <summary>
/// Builds the history views from <see cref="HistoryStore"/> and <see cref="HistoryMath"/>: growth, roster changes,
/// gainers and stallers, possible inactivity and the owner's quiet-members list. Every change without a baseline is
/// null ("not available"), never 0. Each detail view is null when fewer than two snapshot days exist.
/// </summary>
public sealed class HistoryService(
    HistoryStore store,
    WatchlistStore watchlist,
    ISiteSettingsService settings,
    TimeProvider time,
    Events.SignupService? signups = null
)
{
    public const int TrendDays = 90;
    public const int RosterDays = 30;
    public const int RankingSize = 5;
    public static readonly int[] Windows = [7, 30];

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    public async Task<PlayerHistoryVm?> ForPlayerAsync(long governorId, long? uid, CancellationToken ct)
    {
        uid ??= await store.UidOfGovernorAsync(governorId, ct);
        if (uid is not { } u)
            return null;
        var s = await settings.GetAsync(ct);
        var today = Today;
        var days = await store.PlayerAsync(u, today.AddDays(-TrendDays), ct);
        if (days.Count < 2)
            return null;
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        return new PlayerHistoryVm(
            new TrendVm(power, "History.PowerTrend"),
            HistoryMath.Change(power, today, 7, s.HistoryBaselineToleranceDays),
            HistoryMath.Change(power, today, 30, s.HistoryBaselineToleranceDays),
            HistoryMath.Renames(days.Select(d => (d.Day, d.AllianceTag)).ToList()),
            HistoryMath.Renames(days.Select(d => (d.Day, d.Name)).ToList()),
            days[0].Day,
            days[^1].Day
        );
    }

    public async Task<AllianceHistoryVm?> ForAllianceAsync(int kid, string tag, long? aid, CancellationToken ct)
    {
        aid ??= await store.AidOfAsync(kid, tag, ct);
        if (aid is not { } a)
            return null;
        var s = await settings.GetAsync(ct);
        var tol = s.HistoryBaselineToleranceDays;
        var today = Today;
        var days = await store.AllianceAsync(a, today.AddDays(-TrendDays), ct);
        if (days.Count < 2)
            return null;
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var renames = HistoryMath.Renames(days.Select(d => (d.Day, (string?)d.Tag)).ToList());
        var renamedFrom =
            renames.Count > 0 && string.Equals(renames[^1].To, tag, StringComparison.OrdinalIgnoreCase) ? renames[^1].From : null;

        var rosters = await store.RosterDaysAsync(a, today.AddDays(-RosterDays), ct);
        var rosterChanges = new List<(long Uid, DateOnly Day, bool Joined)>();
        for (var i = 1; i < rosters.Count; i++)
            rosterChanges.AddRange(
                HistoryMath.RosterDiff(rosters[i - 1].Members, rosters[i].Members).Select(c => (c.Uid, rosters[i].Day, c.Joined))
            );

        var current = await CurrentMembersAsync(a, rosters, ct);
        var series = await store.PowerOfAsync(current, today.AddDays(-Math.Max(Windows.Max(), s.InactiveDays) - tol), ct);
        var refs = await RefsAsync(current.Concat(rosterChanges.Select(c => c.Uid)).Distinct().ToList(), ct);

        var rankings = Windows
            .Select(w =>
            {
                var changes = current
                    .Select(u => (Uid: u, Change: series.TryGetValue(u, out var p) ? HistoryMath.Change(p, today, w, tol) : null))
                    .Where(c => c.Change is not null)
                    .Select(c => new MemberChangeVm(refs[c.Uid], c.Change!.Value))
                    .ToList();
                return new WindowRankingVm(
                    w,
                    changes.Where(c => c.Change > 0).OrderByDescending(c => c.Change).Take(RankingSize).ToList(),
                    changes.OrderBy(c => c.Change).ThenBy(c => c.Member.Name, StringComparer.CurrentCulture).Take(RankingSize).ToList()
                );
            })
            .ToList();
        var inactive = current
            .Where(u => series.TryGetValue(u, out var p) && HistoryMath.PossiblyInactive(p, today, s.InactiveDays, tol))
            .Select(u => refs[u])
            .OrderBy(m => m.Name, StringComparer.CurrentCulture)
            .ToList();

        return new AllianceHistoryVm(
            new TrendVm(power, "History.PowerTrend"),
            HistoryMath.Change(power, today, 7, tol),
            HistoryMath.Change(power, today, 30, tol),
            renamedFrom,
            rosterChanges
                .OrderByDescending(c => c.Day)
                .ThenBy(c => c.Uid)
                .Select(c => new RosterEventVm(refs[c.Uid], c.Day, c.Joined))
                .ToList(),
            rankings,
            inactive,
            s.InactiveDays,
            days[0].Day,
            days[^1].Day
        );
    }

    public async Task<KingdomHistoryVm?> ForKingdomAsync(int kid, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var today = Today;
        var days = await store.KingdomAsync(kid, today.AddDays(-TrendDays), ct);
        if (days.Count < 2)
            return null;
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        return new KingdomHistoryVm(
            new TrendVm(power, "History.PowerTrend"),
            HistoryMath.Change(power, today, 7, s.HistoryBaselineToleranceDays),
            HistoryMath.Change(power, today, 30, s.HistoryBaselineToleranceDays),
            days[0].Day,
            days[^1].Day
        );
    }

    /// <summary>The 7-day power change of an alliance (Home), or null without a baseline.</summary>
    public async Task<long?> AllianceChange7dAsync(int kid, string tag, long? aid, CancellationToken ct)
    {
        aid ??= await store.AidOfAsync(kid, tag, ct);
        if (aid is not { } a)
            return null;
        var s = await settings.GetAsync(ct);
        var days = await store.AllianceAsync(a, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
        return HistoryMath.Change(days.Select(d => new Point(d.Day, d.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays);
    }

    /// <summary>The 7-day power change of a kingdom from the site's history, or null without a baseline.</summary>
    public async Task<long?> KingdomChange7dAsync(int kid, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var days = await store.KingdomAsync(kid, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
        return HistoryMath.Change(days.Select(d => new Point(d.Day, d.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays);
    }

    /// <summary>The 7-day change of a watched player, for the watchlist.</summary>
    public async Task<(MemberRef? Member, long? Power, long? Change7d)> WatchedPlayerAsync(long governorId, long? uid, CancellationToken ct)
    {
        uid ??= await store.UidOfGovernorAsync(governorId, ct);
        if (uid is not { } u)
            return (null, null, null);
        var change = await WatchedPlayerChangeAsync(governorId, u, ct);
        return (new MemberRef(u, governorId, change.Name), change.Power, change.Change7d);
    }

    /// <summary>The latest name, power and 7-day change of a watched alliance, for the watchlist.</summary>
    public async Task<(string? Name, long? Power, long? Change7d)> WatchedAllianceAsync(
        int kid,
        string tag,
        long? aid,
        CancellationToken ct
    )
    {
        var change = await WatchedAllianceChangeAsync(kid, tag, aid, ct);
        return (change.Name, change.Power, change.Change7d);
    }

    /// <summary>A watched player's latest name and power, 7-day change and latest snapshot day (Home and the watchlist).</summary>
    public async Task<WatchedChange> WatchedPlayerChangeAsync(long governorId, long? uid, CancellationToken ct)
    {
        uid ??= await store.UidOfGovernorAsync(governorId, ct);
        if (uid is not { } u)
            return new WatchedChange(null, null, null, null);
        var s = await settings.GetAsync(ct);
        var days = await store.PlayerAsync(u, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var last = days.LastOrDefault();
        return new WatchedChange(last?.Name, last?.Power, HistoryMath.Change(power, Today, 7, s.HistoryBaselineToleranceDays), last?.Day);
    }

    /// <summary>A watched alliance's latest name and power, 7-day change and latest snapshot day (Home and the watchlist).</summary>
    public async Task<WatchedChange> WatchedAllianceChangeAsync(int kid, string tag, long? aid, CancellationToken ct)
    {
        aid ??= await store.AidOfAsync(kid, tag, ct);
        if (aid is not { } a)
            return new WatchedChange(null, null, null, null);
        var s = await settings.GetAsync(ct);
        var days = await store.AllianceAsync(a, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
        var last = days.LastOrDefault();
        return new WatchedChange(
            last?.Name,
            last?.Power,
            HistoryMath.Change(days.Select(d => new Point(d.Day, d.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays),
            last?.Day
        );
    }

    /// <summary>
    /// The quiet-members review list (<paramref name="selected"/> is "kid/TAG"). The picker offers the home alliance and
    /// watched ones; with <see cref="SiteSettings.QuietMembersAnyAlliance"/> any other alliance can be asked for too (its
    /// history comes from whatever the crawler and visitors have read).
    /// </summary>
    public async Task<QuietMembersVm> QuietMembersAsync(string? selected, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var options = new List<QuietAllianceOption>();
        var aids = new Dictionary<QuietAllianceOption, long?>();
        if (s.HomeKingdomId is { } hk && !string.IsNullOrWhiteSpace(s.HomeAllianceTag))
        {
            var home = new QuietAllianceOption(hk, s.HomeAllianceTag.Trim());
            options.Add(home);
            aids[home] = null;
        }

        foreach (
            var e in (await watchlist.ListAsync(ct)).Where(e => e.Kind == WatchKind.Alliance && e.Kid is not null && e.Tag is not null)
        )
        {
            var o = new QuietAllianceOption(e.Kid!.Value, e.Tag!);
            if (!aids.ContainsKey(o))
            {
                options.Add(o);
                aids[o] = e.Aid;
            }
        }

        if (s.QuietMembersAnyAlliance && Parse(selected) is { } asked && !aids.ContainsKey(asked))
        {
            options.Insert(0, asked);
            aids[asked] = null;
        }

        var pick = options.FirstOrDefault(o => Key(o) == selected) ?? options.FirstOrDefault();
        if (pick is null)
            return new QuietMembersVm(options, null, [], s.QuietMembersDays, false);
        var aid = aids[pick] ?? await store.AidOfAsync(pick.Kid, pick.Tag, ct);
        if (aid is not { } a)
            return new QuietMembersVm(options, pick, [], s.QuietMembersDays, false);

        var today = Today;
        var tol = s.HistoryBaselineToleranceDays;
        var rosters = await store.RosterDaysAsync(a, today.AddDays(-RosterDays), ct);
        var members = await CurrentMembersAsync(a, rosters, ct);
        var from = today.AddDays(-TrendDays);
        var power = await store.PowerOfAsync(members, from, ct);
        var signals = await store.SignalsOfAsync(members, from, ct);
        var latest = await store.LatestAsync(members, ct);

        IReadOnlyDictionary<string, Events.Reliability> reliability = new Dictionary<string, Events.Reliability>();
        var gids = latest
            .Values.Where(l => l.GovernorId is not null)
            .Select(l => l.GovernorId!.Value.ToString(CultureInfo.InvariantCulture))
            .ToList();
        if (signups is not null && gids.Count > 0)
        {
            var min = Math.Max(1, s.EventReliabilityMinEvents);
            reliability = (await signups.ReliabilityAsync(gids, ct))
                .Where(kv => kv.Value.Marked >= min)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        var list = members
            .Select(u =>
            {
                latest.TryGetValue(u, out var l);
                var p = power.TryGetValue(u, out var ps) ? ps : [];
                var (kills, tc) = signals.TryGetValue(u, out var sg) ? sg : ([], []);
                var result = HistoryMath.Quietness([p, kills, tc], today, s.QuietMembersDays, tol);
                var gid = l.GovernorId?.ToString(CultureInfo.InvariantCulture);
                return new QuietMemberVm(
                    new MemberRef(u, l.GovernorId, l.Name),
                    l.Power,
                    result,
                    gid is not null && reliability.TryGetValue(gid, out var r) ? r : null
                );
            })
            .OrderBy(m => m.Result.Status)
            .ThenBy(m => m.Result.LastSignalDay ?? DateOnly.MinValue)
            .ThenBy(m => m.Member.Name, StringComparer.CurrentCulture)
            .ToList();
        return new QuietMembersVm(options, pick, list, s.QuietMembersDays, rosters.Count > 0)
        {
            LatestDay = rosters.Count > 0 ? rosters[^1].Day : null,
        };
    }

    public static string Key(QuietAllianceOption o) => o.Kid.ToString(CultureInfo.InvariantCulture) + "/" + o.Tag;

    /// <summary>"kid/TAG" back into an alliance, or null when either part is not valid.</summary>
    public static QuietAllianceOption? Parse(string? key) =>
        key?.Split('/', 2) is [var k, var t]
        && Features.Input.IdParsing.TryParseKingdomId(k, out var kid)
        && Features.Input.IdParsing.TryParseAllianceTag(t, out var tag)
            ? new QuietAllianceOption(kid, tag)
            : null;

    private async Task<IReadOnlyList<long>> CurrentMembersAsync(
        long aid,
        IReadOnlyList<(DateOnly Day, IReadOnlySet<long> Members)> rosters,
        CancellationToken ct
    ) => rosters.Count > 0 ? rosters[^1].Members.Order().ToList() : await store.MembersOnLatestDayAsync(aid, ct);

    private async Task<IReadOnlyDictionary<long, MemberRef>> RefsAsync(IReadOnlyList<long> uids, CancellationToken ct)
    {
        var latest = await store.LatestAsync(uids, ct);
        return uids.ToDictionary(
            u => u,
            u => latest.TryGetValue(u, out var l) ? new MemberRef(u, l.GovernorId, l.Name) : new MemberRef(u, null, null)
        );
    }
}
