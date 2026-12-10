using System.Globalization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.History;

/// <summary>
/// The quiet list's paging: one page number per group (null = the group's page was not asked for), the alliance-page
/// groups that are open (<c>"signals"</c>, <c>"nodata"</c>), and the rows per page.
/// </summary>
public sealed record QuietPaging(int? QuietPage, int? SignalsPage, int? NoDataPage, IReadOnlySet<string> Open, int Size);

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
    Kingshot_Utils.Features.Events.SignupService? signups = null,
    Microsoft.Extensions.Logging.ILogger<HistoryService>? logger = null,
    ISettings? catalog = null
)
{
    // How far back the trends and rosters look, how long the gainers list is and which windows it ranks: the history.* settings.
    private int TrendDays => catalog.ValueOf(HistorySettings.TrendDays);
    private int RosterDays => catalog.ValueOf(HistorySettings.RosterDays);
    private int RankingSize => catalog.ValueOf(HistorySettings.RankingSize);
    private IReadOnlyList<int> Windows => catalog.ValueOf(HistorySettings.WindowsDays);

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

    /// <summary>What the alliance page hero adds from the stored history: the 7-day change and, when asked, the quiet count.</summary>
    public sealed record AllianceHero(long? Change7d, int? QuietCount);

    /// <summary>
    /// The alliance page's history extras. A failing history query must not take the page down, so each lookup falls back
    /// (no 7-day change, no quiet count) and is logged; only cancellation passes through.
    /// </summary>
    public async Task<AllianceHero> AllianceHeroAsync(int kid, string tag, long? aid, bool withQuiet, CancellationToken ct)
    {
        long? change = null;
        int? quiet = null;
        try
        {
            change = await AllianceChange7dAsync(kid, tag, aid, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The 7-day change of alliance {Kid}/{Tag} could not be read", kid, tag);
        }

        if (withQuiet)
        {
            try
            {
                var list = await QuietMembersAsync(
                    kid.ToString(CultureInfo.InvariantCulture) + "/" + tag,
                    new QuietPaging(null, null, null, new HashSet<string>(), 1),
                    ct
                );
                if (
                    list is { HasRoster: true, Selected: { } picked, Groups.Count: > 0 }
                    && picked.Kid == kid
                    && string.Equals(picked.Tag, tag, StringComparison.OrdinalIgnoreCase)
                )
                    quiet = (int)list.Groups[0].Total;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "The quiet count of alliance {Kid}/{Tag} could not be read", kid, tag);
            }
        }

        return new AllianceHero(change, quiet);
    }

    /// <summary>The 7-day power change of a kingdom from the site's history, or null without a baseline.</summary>
    public async Task<long?> KingdomChange7dAsync(int kid, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var days = await store.KingdomAsync(kid, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
        return HistoryMath.Change(days.Select(d => new Point(d.Day, d.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays);
    }

    /// <summary>
    /// The latest power, 7-day change and latest snapshot day of several kingdoms (My targets). One query per kingdom: the page lists at most
    /// <c>targets.max_per_user</c> targets, and a kingdom series is a few dozen rows. Keyed by kingdom; a kingdom with no stored day has nulls.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, WatchedChange>> WatchedKingdomChangesAsync(
        IReadOnlyCollection<int> kids,
        CancellationToken ct
    )
    {
        var result = new Dictionary<int, WatchedChange>();
        if (kids.Count == 0)
            return result;
        var s = await settings.GetAsync(ct);
        foreach (var kid in kids.Distinct())
        {
            var days = await store.KingdomAsync(kid, Today.AddDays(-7 - s.HistoryBaselineToleranceDays), ct);
            var last = days.LastOrDefault();
            result[kid] = new WatchedChange(
                null,
                last?.Power,
                HistoryMath.Change(days.Select(d => new Point(d.Day, d.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays),
                last?.Day
            );
        }

        return result;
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

    /// <summary>
    /// The watchlist's players in a fixed number of queries however many are watched: the same name, power and 7-day change
    /// as <see cref="WatchedPlayerAsync"/> for each. Keyed by governor ID; a player with no snapshot has a null member.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, (MemberRef? Member, long? Power, long? Change7d)>> WatchedPlayersAsync(
        IReadOnlyCollection<(long GovernorId, long? Uid)> players,
        CancellationToken ct
    )
    {
        var result = new Dictionary<long, (MemberRef?, long?, long?)>();
        if (players.Count == 0)
            return result;
        var unknown = players.Where(p => p.Uid is null).Select(p => p.GovernorId).Distinct().ToList();
        var found = await store.UidsOfGovernorsAsync(unknown, ct);
        var uidOf = players
            .DistinctBy(p => p.GovernorId)
            .ToDictionary(p => p.GovernorId, p => p.Uid ?? (found.TryGetValue(p.GovernorId, out var u) ? u : (long?)null));
        var s = await settings.GetAsync(ct);
        var series = await store.PlayerSeriesAsync(
            uidOf.Values.OfType<long>().Distinct().ToList(),
            Today.AddDays(-7 - s.HistoryBaselineToleranceDays),
            ct
        );
        foreach (var (gid, uid) in uidOf)
        {
            if (uid is not { } u)
            {
                result[gid] = (null, null, null);
                continue;
            }

            var days = series.TryGetValue(u, out var d) ? d : [];
            var last = days.Count > 0 ? days[^1] : default;
            var change = HistoryMath.Change(days.Select(x => new Point(x.Day, x.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays);
            result[gid] = (new MemberRef(u, gid, days.Count > 0 ? last.Name : null), days.Count > 0 ? last.Power : null, change);
        }

        return result;
    }

    /// <summary>
    /// The watchlist's alliances in a fixed number of queries: the same latest name, power and 7-day change as
    /// <see cref="WatchedAllianceAsync"/> for each. Keyed by kingdom and tag (tag compared exactly: the stored tags are case-sensitive, so ABC and abc are two alliances).
    /// </summary>
    public async Task<IReadOnlyDictionary<(int Kid, string Tag), (string? Name, long? Power, long? Change7d)>> WatchedAlliancesAsync(
        IReadOnlyCollection<(int Kid, string Tag, long? Aid)> alliances,
        CancellationToken ct
    )
    {
        var result = new Dictionary<(int, string), (string?, long?, long?)>();
        if (alliances.Count == 0)
            return result;
        var found = await store.AidsOfAsync(alliances.Where(a => a.Aid is null).Select(a => (a.Kid, a.Tag)).Distinct().ToList(), ct);
        var aidOf = alliances
            .GroupBy(a => (a.Kid, a.Tag))
            .ToDictionary(
                g => g.Key,
                g =>
                    g.Select(a => a.Aid).FirstOrDefault(x => x is not null)
                    ?? (found.TryGetValue((g.Key.Kid, g.Key.Tag), out var f) ? f : (long?)null)
            );
        var s = await settings.GetAsync(ct);
        var series = await store.AllianceSeriesAsync(
            aidOf.Values.OfType<long>().Distinct().ToList(),
            Today.AddDays(-7 - s.HistoryBaselineToleranceDays),
            ct
        );
        foreach (var ((kid, tag), aid) in aidOf)
        {
            if (aid is not { } a || !series.TryGetValue(a, out var days) || days.Count == 0)
            {
                result[(kid, tag)] = (null, null, null);
                continue;
            }

            var change = HistoryMath.Change(days.Select(x => new Point(x.Day, x.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays);
            result[(kid, tag)] = (days[^1].Name, days[^1].Power, change);
        }

        return result;
    }

    /// <summary>
    /// Several watched players' changes in a fixed number of queries: the same as <see cref="WatchedPlayerChangeAsync"/> for
    /// each (Home's feed). Keyed by governor ID.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, WatchedChange>> WatchedPlayerChangesAsync(
        IReadOnlyCollection<(long GovernorId, long? Uid)> players,
        CancellationToken ct
    )
    {
        var result = new Dictionary<long, WatchedChange>();
        if (players.Count == 0)
            return result;
        var unknown = players.Where(p => p.Uid is null).Select(p => p.GovernorId).Distinct().ToList();
        var found = await store.UidsOfGovernorsAsync(unknown, ct);
        var uidOf = players
            .DistinctBy(p => p.GovernorId)
            .ToDictionary(p => p.GovernorId, p => p.Uid ?? (found.TryGetValue(p.GovernorId, out var u) ? u : (long?)null));
        var s = await settings.GetAsync(ct);
        var series = await store.PlayerSeriesAsync(
            uidOf.Values.OfType<long>().Distinct().ToList(),
            Today.AddDays(-7 - s.HistoryBaselineToleranceDays),
            ct
        );
        foreach (var (gid, uid) in uidOf)
        {
            if (uid is not { } u)
            {
                result[gid] = new WatchedChange(null, null, null, null);
                continue;
            }

            var days = series.TryGetValue(u, out var d) ? d : [];
            var has = days.Count > 0;
            result[gid] = new WatchedChange(
                has ? days[^1].Name : null,
                has ? days[^1].Power : null,
                HistoryMath.Change(days.Select(x => new Point(x.Day, x.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays),
                has ? days[^1].Day : null
            );
        }

        return result;
    }

    /// <summary>
    /// Several watched alliances' changes in a fixed number of queries: the same as <see cref="WatchedAllianceChangeAsync"/>
    /// for each (Home's feed). Keyed by kingdom and tag, compared exactly (case-sensitive, as the stored tags are).
    /// </summary>
    public async Task<IReadOnlyDictionary<(int Kid, string Tag), WatchedChange>> WatchedAllianceChangesAsync(
        IReadOnlyCollection<(int Kid, string Tag, long? Aid)> alliances,
        CancellationToken ct
    )
    {
        var result = new Dictionary<(int, string), WatchedChange>();
        if (alliances.Count == 0)
            return result;
        var found = await store.AidsOfAsync(alliances.Where(a => a.Aid is null).Select(a => (a.Kid, a.Tag)).Distinct().ToList(), ct);
        var aidOf = alliances
            .GroupBy(a => (a.Kid, a.Tag))
            .ToDictionary(
                g => g.Key,
                g =>
                    g.Select(a => a.Aid).FirstOrDefault(x => x is not null)
                    ?? (found.TryGetValue((g.Key.Kid, g.Key.Tag), out var f) ? f : (long?)null)
            );
        var s = await settings.GetAsync(ct);
        var series = await store.AllianceSeriesAsync(
            aidOf.Values.OfType<long>().Distinct().ToList(),
            Today.AddDays(-7 - s.HistoryBaselineToleranceDays),
            ct
        );
        foreach (var ((kid, tag), aid) in aidOf)
        {
            var days = aid is { } a && series.TryGetValue(a, out var d) ? d : [];
            var has = days.Count > 0;
            result[(kid, tag)] = new WatchedChange(
                has ? days[^1].Name : null,
                has ? days[^1].Power : null,
                HistoryMath.Change(days.Select(x => new Point(x.Day, x.Power)).ToList(), Today, 7, s.HistoryBaselineToleranceDays),
                has ? days[^1].Day : null
            );
        }

        return result;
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
    public async Task<QuietMembersVm> QuietMembersAsync(string? selected, QuietPaging paging, CancellationToken ct)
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
            return new QuietMembersVm(options, null, EmptyGroups(paging.Size), s.QuietMembersDays, false);
        var aid = aids[pick] ?? await store.AidOfAsync(pick.Kid, pick.Tag, ct);
        if (aid is not { } a)
            return new QuietMembersVm(options, pick, EmptyGroups(paging.Size), s.QuietMembersDays, false);

        var today = Today;
        var tol = s.HistoryBaselineToleranceDays;
        var rosters = await store.RosterDaysAsync(a, today.AddDays(-RosterDays), ct);
        var members = await CurrentMembersAsync(a, rosters, ct);
        var from = today.AddDays(-TrendDays);
        var power = await store.PowerOfAsync(members, from, ct);
        var signals = await store.SignalsOfAsync(members, from, ct);
        var latest = await store.LatestAsync(members, ct);

        var list = members
            .Select(u =>
            {
                latest.TryGetValue(u, out var l);
                var p = power.TryGetValue(u, out var ps) ? ps : [];
                var (kills, tc) = signals.TryGetValue(u, out var sg) ? sg : ([], []);
                var result = HistoryMath.Quietness([p, kills, tc], today, s.QuietMembersDays, tol);
                return new QuietMemberVm(new MemberRef(u, l.GovernorId, l.Name), l.Power, result, null);
            })
            .OrderBy(m => m.Result.Status)
            .ThenBy(m => m.Result.LastSignalDay ?? DateOnly.MinValue)
            .ThenBy(m => m.Member.Name, StringComparer.CurrentCulture)
            .ToList();

        // Each group is paged in memory. Only the rows that are shown get a reliability lookup, below.
        var groups = new List<QuietGroupVm>();
        foreach (
            var (status, name, page) in new (QuietStatus Status, string Name, int? Page)[]
            {
                (QuietStatus.Quiet, "quiet", paging.QuietPage),
                (QuietStatus.RecentSignals, "signals", paging.SignalsPage),
                (QuietStatus.NotEnoughData, "nodata", paging.NoDataPage),
            }
        )
        {
            var rows = list.Where(m => m.Result.Status == status).ToList();
            Paged<QuietMemberVm>? shown = null;
            if (status == QuietStatus.Quiet || paging.Open.Contains(name) || page is not null)
            {
                var req = PageRequest.From(page, paging.Size).ClampTo(rows.Count);
                shown = new Paged<QuietMemberVm>(rows.Skip(req.Offset).Take(req.Size).ToList(), req.Page, req.Size, rows.Count);
            }

            groups.Add(new QuietGroupVm(status, rows.Count, shown));
        }

        var shownRows = groups.Where(g => g.Page is not null).SelectMany(g => g.Page!.Items).ToList();
        var gids = shownRows
            .Where(m => m.Member.GovernorId is not null)
            .Select(m => m.Member.GovernorId!.Value.ToString(CultureInfo.InvariantCulture))
            .ToList();
        IReadOnlyDictionary<string, Kingshot_Utils.Features.Events.Reliability> reliability =
            new Dictionary<string, Kingshot_Utils.Features.Events.Reliability>();
        if (signups is not null && gids.Count > 0)
        {
            var min = Math.Max(1, s.EventReliabilityMinEvents);
            reliability = (await signups.ReliabilityAsync(gids, ct))
                .Where(kv => kv.Value.Marked >= min)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        QuietMemberVm WithReliability(QuietMemberVm m) =>
            m.Member.GovernorId is { } g && reliability.TryGetValue(g.ToString(CultureInfo.InvariantCulture), out var r)
                ? m with
                {
                    Reliability = r,
                }
                : m;

        var withReliability = groups
            .Select(g => g.Page is null ? g : g with { Page = g.Page with { Items = g.Page.Items.Select(WithReliability).ToList() } })
            .ToList();
        return new QuietMembersVm(options, pick, withReliability, s.QuietMembersDays, rosters.Count > 0)
        {
            LatestDay = rosters.Count > 0 ? rosters[^1].Day : null,
        };
    }

    /// <summary>The three groups with nothing in them (no alliance, or no members to show).</summary>
    private static IReadOnlyList<QuietGroupVm> EmptyGroups(int size) =>
        new[] { QuietStatus.Quiet, QuietStatus.RecentSignals, QuietStatus.NotEnoughData }
            .Select(status => new QuietGroupVm(status, 0, new Paged<QuietMemberVm>([], 1, size, 0)))
            .ToList();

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
