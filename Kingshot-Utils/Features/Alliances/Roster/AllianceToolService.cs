using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Charts;
using Kingshot_Utils.Features.Intel.Profile;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>
/// What the alliance page adds to the live roster (spec S4 §4.6, fix plan §3.6): the 7-day change, troop tier and flags of every member, the
/// pulse strip, and the data of the Quiet, Growth, Changes and History tabs. It reads stored snapshots, events and troops only and makes no
/// MightPulse call. Every read is set based (no query per member). Each part fails alone: a part that cannot be read is left out and the roster still shows.
/// Opted-out members (surface Roster) get no extras, no flags and no place in the movers, stalling, rankings, quiet lists or feeds.
/// </summary>
[ListsPlayers(PrivacySurface.Roster)]
public sealed class AllianceToolService(
    HistoryStore store,
    HistoryService history,
    TroopStore troops,
    IInsightEngine insights,
    IChangeFeed feed,
    IPlayerPrivacy privacy,
    ISettings settings,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    IStringLocalizer<SharedResource> l,
    ILogger<AllianceToolService> logger
)
{
    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    private async Task<T> Safe<T>(Func<Task<T>> read, T fallback)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A part of the alliance page could not be built");
            return fallback;
        }
    }

    // ---- roster extras and the pulse strip ---------------------------------------------------------------------------

    public async Task<AllianceToolData> LoadAsync(AllianceDetailsVm a, RosterAccess who, CancellationToken ct)
    {
        var o = AllianceOptions.From(settings);
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var today = Today;
        var tol = (await siteSettings.GetAsync(ct)).HistoryBaselineToleranceDays;

        var governors = a.Roster
            .Where(m => !removed.Contains(m.GovernorId))
            .Select(m => long.TryParse(m.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var g) ? g : 0)
            .Where(g => g > 0)
            .ToList();
        var uidOf = await Safe(() => store.UidsOfGovernorsAsync(governors, ct), new Dictionary<long, long>());
        var uids = uidOf.Values.Distinct().ToList();

        var span = Math.Max(7, Math.Max(o.JoinedBadgeDays, o.PulseWindowDays)) + tol + 1;
        var series = await Safe(() => store.PowerOfAsync(uids, today.AddDays(-span), ct), new Dictionary<long, IReadOnlyList<Point>>());
        var tiers = who.TiersAllowed && uids.Count > 0
            ? await Safe(() => troops.GetManyAsync(uids, ct), new Dictionary<long, StoredTroops>())
            : new Dictionary<long, StoredTroops>();
        var quiet = who.QuietAllowed ? await Safe(() => QuietGovernorsAsync(a, ct), null) : null;
        var (joined, baselineRoster) = await Safe(() => JoinedAsync(a, o.JoinedBadgeDays, today, ct), (new HashSet<long>(), false));
        // Only the joined players need their earliest stored day (nobody else can be New), so most pages skip this read.
        var firstDay = baselineRoster && joined.Count > 0 ? await Safe<IReadOnlyDictionary<long, DateOnly>?>(() => store.FirstDayOfAsync(joined, ct), null) : null;

        var rows = new List<AllianceMemberVm>(a.Roster.Count);
        var pulseMembers = new List<PulseMember>();
        foreach (var m in a.Roster)
        {
            if (removed.Contains(m.GovernorId) || !long.TryParse(m.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var gov) || !uidOf.TryGetValue(gov, out var uid))
            {
                rows.Add(m);
                continue;
            }

            series.TryGetValue(uid, out var s);
            s ??= [];
            var delta = HistoryMath.Change(s, today, 7, tol);
            var baseline = HistoryMath.Baseline(s, today, 7, tol)?.Value;
            var isJoined = baselineRoster && joined.Contains(uid);
            // "New" = joined, and the player's earliest stored observation (not just the short series read above) falls inside the window.
            DateOnly? first = firstDay is not null && firstDay.TryGetValue(uid, out var fd) ? fd : null;
            var isNew = IsNewPlayer(isJoined, first, today.AddDays(-o.JoinedBadgeDays));
            rows.Add(
                m with
                {
                    Delta7 = delta,
                    Delta7Pct = PulseMath.Percent(delta, baseline),
                    BestTier = tiers.TryGetValue(uid, out var t) ? t.Troops.BestTier : null,
                    Joined = isJoined,
                    IsNew = isNew,
                    Quiet = quiet?.Contains(m.GovernorId) == true,
                }
            );
            pulseMembers.Add(new PulseMember(m.GovernorId, m.NickName, m.AvatarUrl, s));
        }

        var pulse = o.PulseEnabled ? await Safe(() => PulseAsync(a, pulseMembers, who, o, today, tol, ct), null) : null;
        return new AllianceToolData(rows, pulse, quiet?.Count);
    }

    /// <summary>New = joined, and the earliest stored observation is known and after the window start; unknown means not new.</summary>
    internal static bool IsNewPlayer(bool joined, DateOnly? firstStoredDay, DateOnly windowStart) => joined && firstStoredDay is { } d && d > windowStart;

    /// <summary>The governor ids of this alliance's quiet members, or null when the history cannot say for exactly this alliance.</summary>
    private async Task<HashSet<string>?> QuietGovernorsAsync(AllianceDetailsVm a, CancellationToken ct)
    {
        var list = await QuietListAsync(a, ct);
        if (list is not { HasRoster: true } || list.Groups.Count == 0)
            return null;
        return list.Groups[0].Page?.Items.Where(m => m.Member.GovernorId is not null).Select(m => m.Member.GovernorId!.Value.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal) ?? [];
    }

    /// <summary>The stored quiet list when it is for exactly this alliance (the history falls back to another alliance when it may not show this one).</summary>
    private async Task<QuietMembersVm?> QuietListAsync(AllianceDetailsVm a, CancellationToken ct)
    {
        var key = a.Kid.ToString(CultureInfo.InvariantCulture) + "/" + a.Tag;
        var open = new HashSet<string>(["signals", "nodata"], StringComparer.Ordinal);
        var list = await history.QuietMembersAsync(key, new QuietPaging(null, null, null, open, PageRequest.MaxSize), ct);
        return list.Selected is { } picked && picked.Kid == a.Kid && string.Equals(picked.Tag, a.Tag, StringComparison.OrdinalIgnoreCase) ? list : null;
    }

    /// <summary>The uids that are in the latest complete roster but not in the last one on or before the start of the badge window; false when there is no such earlier roster.</summary>
    private async Task<(HashSet<long> Joined, bool HasBaseline)> JoinedAsync(AllianceDetailsVm a, int days, DateOnly today, CancellationToken ct)
    {
        var aid = a.Aid ?? await store.AidOfAsync(a.Kid, a.Tag, ct);
        if (aid is not { } id)
            return ([], false);
        var rosters = await store.RosterDaysAsync(id, today.AddDays(-days - 14), ct);
        if (rosters.Count < 2)
            return ([], false);
        var start = today.AddDays(-days);
        var baseline = rosters.LastOrDefault(r => r.Day <= start);
        if (baseline.Members is null)
            return ([], false);
        return (rosters[^1].Members.Where(u => !baseline.Members.Contains(u)).ToHashSet(), true);
    }

    private async Task<AlliancePulse> PulseAsync(AllianceDetailsVm a, IReadOnlyList<PulseMember> members, RosterAccess who, AllianceOptions o, DateOnly today, int tol, CancellationToken ct)
    {
        var stored = PulseMath.Compute(members, today, o.PulseWindowDays, o.PulseStallPercent, o.PulseMinDays, o.PulseMoversShown, 3, tol);
        var aid = a.Aid ?? await store.AidOfAsync(a.Kid, a.Tag, ct);
        var days = aid is { } id ? await store.AllianceAsync(id, today.AddDays(-o.PulseWindowDays - tol - 1), ct) : [];
        var power = days.Select(d => new Point(d.Day, d.Power)).ToList();
        var change = HistoryMath.Change(power, today, o.PulseWindowDays, tol);
        var pct = PulseMath.Percent(change, HistoryMath.Baseline(power, today, o.PulseWindowDays, tol)?.Value);
        RelLabel? rel = null;
        if (who.VerdictsAllowed && settings.Current(InsightSettings.Enabled))
        {
            var insight = await Safe(() => insights.AllianceAsync(a.Kid, a.Tag, ct), null);
            rel = insight?.Series.FirstOrDefault(s => s.Metric == "power")?.Rel7?.Label;
        }

        return new AlliancePulse(stored, new PulseGrowth(change, pct, power, rel), o.PulseWindowDays, o.PulseMinDays);
    }

    // ---- tabs --------------------------------------------------------------------------------------------------------

    public async Task<QuietTab> QuietTabAsync(AllianceDetailsVm a, CancellationToken ct)
    {
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var list = await Safe(() => QuietListAsync(a, ct), null);
        if (list is null)
            return new QuietTab(false, false, null, 0, []);
        bool Shown(QuietMemberVm m) => m.Member.GovernorId is not { } g || !removed.Contains(g.ToString(CultureInfo.InvariantCulture));
        var groups = list.Groups.Select(g => new QuietTabGroup(g.Status, (g.Page?.Items ?? []).Where(Shown).ToList())).ToList();
        return new QuietTab(true, list.HasRoster, list.LatestDay, list.Days, groups);
    }

    public async Task<GrowthTab> GrowthTabAsync(AllianceDetailsVm a, CancellationToken ct)
    {
        var o = AllianceOptions.From(settings);
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var visible = new AllianceDetailsVm
        {
            Kid = a.Kid,
            Tag = a.Tag,
            Aid = a.Aid,
            Name = a.Name,
            Power = a.Power,
            Roster = a.Roster.Select(m => removed.Contains(m.GovernorId) ? m with { NickName = null } : m).ToList(),
        };
        var side = AllianceCompare.Summarize(visible, a.ColourIndex, o.TcBucketBounds, o.PowerBandCount);
        var vm = await Safe(() => history.ForAllianceAsync(a.Kid, a.Tag, a.Aid, ct), null);
        bool Shown(MemberRef m) => m.GovernorId is not { } g || !removed.Contains(g.ToString(CultureInfo.InvariantCulture));
        var rankings = (vm?.Rankings ?? [])
            .Select(w => w with { Gainers = w.Gainers.Where(c => Shown(c.Member)).ToList(), Stallers = w.Stallers.Where(c => Shown(c.Member)).ToList() })
            .ToList();
        var top = a.Roster.Where(m => m.Power is not null).OrderByDescending(m => m.Power).Take(o.TopNPower).ToList();
        return new GrowthTab(rankings, side, o.TopNPower, top.Count > 0 ? top.Sum(m => m.Power!.Value) : null, vm is not null)
        {
            PossiblyInactive = (vm?.PossiblyInactive ?? []).Where(Shown).ToList(),
            InactiveDays = vm?.InactiveDays ?? 0,
        };
    }

    /// <summary>The change kinds each chip of the Changes tab asks for. <c>all</c> asks for none, which means every kind.</summary>
    public static IReadOnlyCollection<string>? KindsOf(string chip) =>
        chip switch
        {
            "members" => [ChangeKinds.MemberJoined, ChangeKinds.MemberLeft],
            "ranks" => [ChangeKinds.MemberPromoted, ChangeKinds.MemberDemoted],
            "power" => [ChangeKinds.PowerSwing],
            _ => null,
        };

    public static string ChipOf(string? chip) => chip is "members" or "ranks" or "power" ? chip : "all";

    public async Task<ChangesTab> ChangesTabAsync(AllianceDetailsVm a, string path, string chip, long? before, CancellationToken ct)
    {
        var o = AllianceOptions.From(settings);
        var window = settings.Current(ChangeSettings.AllianceWindowDays);
        var chips = new[] { "all", "members", "ranks", "power" }
            .Select(k => new ChangeChip(k, l["Alliances.Changes.Chip." + k].Value, path + "?tab=changes" + (k == "all" ? "" : "&chip=" + k), k == chip))
            .ToList();
        var aid = a.Aid ?? await Safe(() => store.AidOfAsync(a.Kid, a.Tag, ct), null);
        if (aid is not { } id)
            return new ChangesTab([], chips, null, false, window);
        try
        {
            var rows = await feed.ForAllianceAsync(id, before, o.ChangesRows + 1, new ChangeFilter(KindsOf(chip)), ct);
            var shown = rows.Take(o.ChangesRows).ToList();
            var names = await store.LatestAsync(shown.Where(e => e.SubjectUid > 0).Select(e => e.SubjectUid).Distinct().ToList(), ct);
            var list = shown
                .Select(e => (e, text: AllianceChangeText.Sentence(l, e, e.SubjectUid > 0 && names.TryGetValue(e.SubjectUid, out var n) ? n.Name : null)))
                .Where(x => x.text.Length > 0)
                .Select(x => new AllianceChangeRow("change-" + x.e.Id.ToString(CultureInfo.InvariantCulture), x.text, AllianceChangeText.Icon(x.e), AllianceChangeText.Tone(x.e), x.e.Day))
                .ToList();
            var more = rows.Count > o.ChangesRows && shown.Count > 0
                ? path + "?tab=changes" + (chip == "all" ? "" : "&chip=" + chip) + "&before=" + shown[^1].Id.ToString(CultureInfo.InvariantCulture)
                : null;
            return new ChangesTab(list, chips, more, false, window);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The change feed of alliance {Kid}/{Tag} could not be loaded", a.Kid, a.Tag);
            return new ChangesTab([], chips, null, true, window);
        }
    }

    public async Task<HistoryTab> HistoryTabAsync(AllianceDetailsVm a, string path, string? metricAsked, int? rangeAsked, CancellationToken ct)
    {
        var retention = (await siteSettings.GetAsync(ct)).SnapshotRetentionDays;
        var offered = ChartRanges.Offered(settings.Current(ChartSettings.RangesDays), retention);
        var days = ChartRanges.Pick(offered, rangeAsked, settings.Current(ChartSettings.DefaultRangeDays));
        var metric = metricAsked == "members" ? "members" : "power";
        var minPoints = settings.Current(InsightSettings.MinPoints);
        var gap = settings.Current(InsightSettings.AnomalyMaxGapDays);
        var aid = a.Aid ?? await Safe(() => store.AidOfAsync(a.Kid, a.Tag, ct), null);
        IReadOnlyList<AllianceDay> rows = aid is { } id ? await Safe(() => store.AllianceAsync(id, Today.AddDays(-days), ct), []) : [];
        var subject = l[metric == "members" ? "Alliances.Members" : "Players.Power"].Value;
        string Href(string m, int d) => $"{path}?tab=history&metric={m}&range={d.ToString(CultureInfo.InvariantCulture)}";
        var usable = new Dictionary<string, int>
        {
            ["power"] = rows.Count(r => r.Power is not null),
            ["members"] = rows.Count(r => r.MemberCount is not null),
        };
        var plot = ChartBuilder.Build(
            [new ChartSeries(subject, rows.Select(r => new Point(r.Day, metric == "members" ? r.MemberCount : r.Power)).ToList())],
            [],
            ChartSettings.Options(settings, minPoints, gap)
        );
        var tabs = new[] { "power", "members" }
            .Select(m => new ChartTabVm(l[m == "members" ? "Alliances.Members" : "Players.Power"].Value, Href(m, days), m == metric, usable[m] < minPoints))
            .ToList();
        var ranges = offered.Select(d => new ChartRangeVm(d, Href(metric, d), d == days)).ToList();
        var renames = HistoryMath.Renames(rows.Select(r => (r.Day, (string?)r.Tag)).ToList());
        var renamedFrom = renames.Count > 0 && string.Equals(renames[^1].To, a.Tag, StringComparison.OrdinalIgnoreCase) ? renames[^1].From : null;
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var stored = await Safe(() => history.ForAllianceAsync(a.Kid, a.Tag, a.Aid, ct), null);
        var changes = (stored?.RosterChanges ?? []).Where(c => c.Member.GovernorId is not { } g || !removed.Contains(g.ToString(CultureInfo.InvariantCulture))).ToList();
        return new HistoryTab(new IntelChartVm("alliance-chart", l["Alliances.History.Title"].Value, subject, plot, days, gap, tabs, ranges, "", ""), renamedFrom, changes);
    }
}
