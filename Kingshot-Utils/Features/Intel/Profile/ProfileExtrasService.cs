using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Charts;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Sensitive;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Profile;

/// <summary>What the controller knows about the visitor's access, so the service never asks twice.</summary>
public sealed record ProfileAccess(bool HeroesAllowed, FeatureGate? ShieldGate, bool HistoryAllowed);

/// <summary>
/// Everything the player profile adds to the live read (spec S4 §4.5): verdict lines, rank chips, the peers, the hero lineup, the badge row,
/// the chart, the change feed and former names. It reads stored snapshots, events and troops only and makes no MightPulse call. Each part is
/// built on its own: one that fails (or is not allowed) is left out and the page renders the rest.
/// </summary>
[ListsPlayers(PrivacySurface.Profile)]
public sealed class ProfileExtrasService(
    IInsightEngine insights,
    IChangeFeed feed,
    HistoryStore history,
    TroopStore troops,
    IGameArt art,
    IGameData gameData,
    IAccessService access,
    IPlayerPrivacy privacy,
    ISettings settings,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    IStringLocalizer<SharedResource> l,
    ILogger<ProfileExtrasService> logger
)
{
    public const string MetricPower = "power";
    public const string MetricKills = "kills";
    public const string MetricTc = "tc_level";

    private static readonly string[] Metrics = [MetricPower, MetricKills, MetricTc];

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    public async Task<ProfileExtrasVm> BuildAsync(PlayerProfileVm p, ProfileAccess who, ProfileQuery q, CancellationToken ct)
    {
        var options = ProfileOptions.From(settings);
        long.TryParse(p.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var governorId);
        var uid = p.Uid ?? (governorId > 0 ? await Safe(() => history.UidOfGovernorAsync(governorId, ct), null) : null);

        PlayerInsight? insight = null;
        if (uid is { } known && settings.Current(InsightSettings.Enabled))
            insight = await Safe(() => insights.PlayerAsync(new PlayerInsightRequest(known, governorId > 0 ? governorId : null, (int?)p.Kid), ct), null);
        var usable = insight is { Status: InsightStatus.Ok or InsightStatus.Thin };

        var verdicts = usable ? await AllowedVerdictsAsync(insight!, ct) : [];
        var series = usable ? insight!.Series : [];
        var trend = usable && await access.CanAsync("insights.verdicts", ct) ? series.FirstOrDefault(s => s.Metric == MetricPower)?.Trend ?? TrendLabel.Unknown : TrendLabel.Unknown;

        var lineup = who.HeroesAllowed ? await LineupAsync(p, options, q, ct) : [];
        var changesGate = who.HistoryAllowed ? await access.GateAsync("history.changes", ct) : new FeatureGate.Allowed();
        var path = "/players/" + Uri.EscapeDataString(p.GovernorId);

        return new ProfileExtrasVm
        {
            InsightStatus = insight?.Status ?? InsightStatus.NoData,
            Verdicts = verdicts.Take(options.VerdictLinesMax).ToList(),
            Trend = trend,
            Tiles = Tiles(p, series),
            Peers = usable && insight!.Neighbours.Count > 0 && await access.CanAsync("insights.percentiles", ct) ? await PeersAsync(insight.Neighbours, ct) : [],
            Lineup = lineup,
            HeroCount = p.Heroes.Count,
            GearAllUnknown = lineup.Count > 0 && lineup.All(h => !h.Gear.Known),
            Badges = await BadgesAsync(p, who, uid, options, ct),
            Chart = !who.HistoryAllowed ? null : uid is { } chartUid ? await ChartAsync(chartUid, path, q, ct) : await EmptyChartAsync(path, q, ct),
            Changes = who.HistoryAllowed && changesGate is FeatureGate.Allowed && uid is { } feedUid ? await FeedAsync(feedUid, options, ct) : null,
            ChangesGate = changesGate is FeatureGate.Allowed or FeatureGate.Hidden ? null : changesGate,
            Aka = who.HistoryAllowed && uid is { } akaUid ? await AkaAsync(akaUid, p.NickName, options, ct) : new AkaNames([], 0),
        };
    }

    private async Task<T> Safe<T>(Func<Task<T>> read, T fallback)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A part of the player profile could not be built");
            return fallback;
        }
    }

    // ---- verdicts ----------------------------------------------------------------------------------------------------

    /// <summary>Percentile lines need <c>insights.percentiles</c>, the projection <c>insights.projections</c>, an anomaly <c>insights.anomalies</c>; all need <c>insights.verdicts</c>.</summary>
    private async Task<IReadOnlyList<Verdict>> AllowedVerdictsAsync(PlayerInsight insight, CancellationToken ct)
    {
        if (!await access.CanAsync("insights.verdicts", ct))
            return [];
        var percentiles = await access.CanAsync("insights.percentiles", ct);
        var projections = await access.CanAsync("insights.projections", ct);
        var anomalies = await access.CanAsync("insights.anomalies", ct);
        return insight
            .Verdicts.Where(v =>
                v.Id switch
                {
                    "percentile" or "neighbours" => percentiles,
                    "projection" => projections,
                    "anomaly" => anomalies,
                    _ => true,
                }
            )
            .ToList();
    }

    // ---- stat tiles --------------------------------------------------------------------------------------------------

    private static IReadOnlyList<StatTileVm> Tiles(PlayerProfileVm p, IReadOnlyList<SeriesInsight> series)
    {
        long? Delta(string metric) => series.FirstOrDefault(s => s.Metric == metric)?.Delta7;

        RankChipVm? Rank(string slug)
        {
            var row = p.Ranks.FirstOrDefault(r => r.BoardSlug == slug && r.KingdomRank is > 0);
            if (row?.KingdomRank is not { } rank)
                return null;
            var href = p.Kid is { } kid ? $"/kingdoms/{kid.ToString(CultureInfo.InvariantCulture)}/boards/{slug}" : null;
            return new RankChipVm(rank, p.Kid, href);
        }

        return
        [
            new("power", Rank("personal_power"), Delta(MetricPower)),
            new("kills", Rank("kills"), Delta(MetricKills)),
            new("town-center", Rank("town_center"), Delta(MetricTc)),
            new("vip", null, null),
        ];
    }

    // ---- peers -------------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<PeerVm>> PeersAsync(IReadOnlyList<Neighbour> neighbours, CancellationToken ct)
    {
        var shown = await privacy.FilterAsync(neighbours, n => new PlayerRef(null, n.Uid.ToString(CultureInfo.InvariantCulture)), PrivacySurface.Profile, ct);
        if (shown.Count == 0)
            return [];
        var latest = await Safe<IReadOnlyDictionary<long, (long? GovernorId, string? Name, long? Power, long? AllianceAid, DateOnly Day)>>(() => history.LatestAsync(shown.Select(n => n.Uid).ToList(), ct), new Dictionary<long, (long? GovernorId, string? Name, long? Power, long? AllianceAid, DateOnly Day)>());
        // The removal list may hold only the governor ID: check again with both IDs once the stored copy names it.
        shown = await privacy.FilterAsync(
            shown,
            n => new PlayerRef(latest.TryGetValue(n.Uid, out var r) && r.GovernorId is > 0 ? r.GovernorId.Value.ToString(CultureInfo.InvariantCulture) : null, n.Uid.ToString(CultureInfo.InvariantCulture)),
            PrivacySurface.Profile,
            ct
        );
        return shown
            .Select(n =>
            {
                latest.TryGetValue(n.Uid, out var row);
                var gid = row.GovernorId;
                // A player with no known governor ID has no page to link to: the row is plain text.
                var href = gid is > 0 ? "/players/" + gid.Value.ToString(CultureInfo.InvariantCulture) : null;
                return new PeerVm(n.Name ?? row.Name, href, n.RankGap, n.Power);
            })
            .ToList();
    }

    // ---- heroes ------------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<LineupHeroVm>> LineupAsync(PlayerProfileVm p, ProfileOptions o, ProfileQuery q, CancellationToken ct)
    {
        var list = new List<LineupHeroVm>();
        foreach (var entry in ProfileMath.Lineup(p.Heroes, o.HeroLineupCount))
        {
            var hero = entry.Hero;
            var key = hero.Name?.Trim().ToLowerInvariant();
            var portrait = await Safe(() => art.HeroAsync(hero.Name, key, hero.Quality, 64, hero.SourceIconUrl, ct), new GameArtVm(KGameArtKind.Hero, hero.Name, null, hero.Quality, 64));
            var icons = new List<GearIconVm>();
            foreach (var g in hero.Gear.Take(o.GearSlotsPerHero))
            {
                var icon = await Safe(() => art.GearAsync(g.Name, g.Slot, g.Quality, 32, ct), new GameArtVm(KGameArtKind.Gear, g.Name, null, g.Quality, 32, g.Slot));
                icons.Add(new GearIconVm(icon, g.EnhancementLevel));
            }

            list.Add(new LineupHeroVm(entry, portrait, ProfileMath.Completion(hero.Gear, o.GearFullEnhancement, o.GearSlotsPerHero), icons));
        }

        return list;
    }

    // ---- badges ------------------------------------------------------------------------------------------------------

    private async Task<BadgeRowVm> BadgesAsync(PlayerProfileVm p, ProfileAccess who, long? uid, ProfileOptions o, CancellationToken ct)
    {
        var all = new List<BadgeVm>();
        if (ShieldBadge(p.Shield, who.ShieldGate) is { } shield)
            all.Add(shield);
        if (p.Office is { } office)
            all.Add(new BadgeVm("office", await OfficeNameAsync(office, o, ct)));
        if (ProfileMath.LanguageLabel(p.Language) is { } language)
            all.Add(new BadgeVm("language", language));

        if (settings.Current(TroopSettings.IncludeTroops) && uid is { } troopUid && await access.CanAsync("player.troops", ct))
        {
            var stored = await Safe(() => troops.GetAsync(troopUid, ct), null);
            var chips = TroopBadgesVm.From(stored);
            if (chips.Badges.Count == 0)
                all.Add(new BadgeVm("troops-none", l["Troops.NotAvailable"].Value));
            foreach (var b in chips.Badges)
                all.Add(new BadgeVm("troop", ProfileText.TroopChip(l, b), chips.DataUtc is { } at ? string.Format(l["Troops.AsOf"].Value, at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)) : null, Troop: b));
        }

        var (shown, folded) = ProfileMath.FoldChips(all, o.BadgeMax);
        return new BadgeRowVm(shown, folded);
    }

    /// <summary>
    /// The shield chip (spec S4 §4.5.1). A granted visitor gets the state with its data time; a visitor who could be granted it by signing in gets one muted
    /// chip that links to the gate; everyone else gets nothing. A copy with no data time gives nothing (the times could not be read).
    /// </summary>
    private BadgeVm? ShieldBadge(ShieldState? shield, FeatureGate? gate)
    {
        if (shield is null)
        {
            return gate switch
            {
                FeatureGate.NeedsSignIn or FeatureGate.Preview => new BadgeVm("shield-gate", l["Profile.Shield.SignIn"].Value, null, "/signin", "muted"),
                FeatureGate.NeedsLink or FeatureGate.NeedsVerification => new BadgeVm("shield-gate", l["Profile.Shield.Verify"].Value, null, "/account#acct-player", "muted"),
                FeatureGate.NeedsPlan => new BadgeVm("shield-gate", l["Profile.Shield.Plan"].Value, null, "/plans", "muted"),
                _ => null,
            };
        }

        if (shield.DataAsOfUtc is not { } asOf)
            return null;
        var now = time.GetUtcNow();
        var fresh = shield.IsFresh(now);
        var age = AgeText(now - asOf);
        string text;
        string state;
        if (!fresh)
        {
            text = l["Profile.Shield.MayHaveChanged"].Value;
            state = "stale";
        }
        else if (shield.IsActive(now))
        {
            var ends = shield.EndsUtc!.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
            text = string.Format(l[shield.Kind == ShieldKind.Burn ? "Players.Shield.Burn" : "Players.Shield.Active"].Value, ends);
            state = "active";
        }
        else
        {
            text = l["Players.Shield.None"].Value;
            state = "none";
        }

        return new BadgeVm("shield", text, asOf.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC", null, state, null, string.Format(l["Profile.Shield.AsOf"].Value, age));
    }

    /// <summary>"12 min ago", "3 h ago", "2 d ago".</summary>
    internal string AgeText(TimeSpan age) =>
        age.TotalMinutes < 1 ? l["Profile.Age.Now"].Value
        : age.TotalHours < 1 ? string.Format(l["Profile.Age.Minutes"].Value, (int)age.TotalMinutes)
        : age.TotalDays < 1 ? string.Format(l["Profile.Age.Hours"].Value, (int)age.TotalHours)
        : string.Format(l["Profile.Age.Days"].Value, (int)age.TotalDays);

    private async Task<string> OfficeNameAsync(int office, ProfileOptions o, CancellationToken ct)
    {
        var row = await Safe(() => gameData.RowAsync(o.OfficeTable, office.ToString(CultureInfo.InvariantCulture), ct), null);
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return row?.Text("name_" + culture) ?? row?.Text("name_en") ?? string.Format(l["Profile.Office.Fallback"].Value, office);
    }

    // ---- chart -------------------------------------------------------------------------------------------------------

    private async Task<(int Days, IReadOnlyList<int> Offered)> RangeAsync(ProfileQuery q, CancellationToken ct)
    {
        var retention = (await siteSettings.GetAsync(ct)).SnapshotRetentionDays;
        var offered = ChartRanges.Offered(settings.Current(ChartSettings.RangesDays), retention);
        return (ChartRanges.Pick(offered, q.RangeDays, settings.Current(ChartSettings.DefaultRangeDays)), offered);
    }

    private static string Href(string path, string metric, int days) => $"{path}?metric={metric}&range={days.ToString(CultureInfo.InvariantCulture)}#history";

    private static string MetricLabelKey(string metric) =>
        metric switch
        {
            MetricKills => "Players.Kills",
            MetricTc => "Players.TownCenter",
            _ => "Players.Power",
        };

    private async Task<IntelChartVm> EmptyChartAsync(string path, ProfileQuery q, CancellationToken ct)
    {
        var (days, offered) = await RangeAsync(q, ct);
        var metric = Metric(q);
        return new IntelChartVm("player-chart", l["Profile.Chart.Title"].Value, l[MetricLabelKey(metric)].Value, null, days, settings.Current(InsightSettings.AnomalyMaxGapDays), MetricTabs(path, metric, days, null), RangeChips(path, metric, days, offered), "", "");
    }

    private static string Metric(ProfileQuery q) => q.Metric is { } m && Metrics.Contains(m) ? m : MetricPower;

    private IReadOnlyList<ChartTabVm> MetricTabs(string path, string metric, int days, IReadOnlyDictionary<string, int>? usable) =>
        Metrics.Select(m => new ChartTabVm(l[MetricLabelKey(m)].Value, Href(path, m, days), m == metric, usable is not null && usable.GetValueOrDefault(m) < settings.Current(InsightSettings.MinPoints))).ToList();

    private static IReadOnlyList<ChartRangeVm> RangeChips(string path, string metric, int days, IReadOnlyList<int> offered) =>
        offered.Select(d => new ChartRangeVm(d, Href(path, metric, d), d == days)).ToList();

    private async Task<IntelChartVm> ChartAsync(long uid, string path, ProfileQuery q, CancellationToken ct)
    {
        var (days, offered) = await RangeAsync(q, ct);
        var metric = Metric(q);
        var minPoints = settings.Current(InsightSettings.MinPoints);
        var gapNote = settings.Current(InsightSettings.AnomalyMaxGapDays);
        var title = l["Profile.Chart.Title"].Value;
        var subject = l[MetricLabelKey(metric)].Value;
        IReadOnlyList<PlayerDay> rows = await Safe(() => history.PlayerAsync(uid, Today.AddDays(-days), ct), []);

        long? Value(PlayerDay d, string m) =>
            m switch
            {
                MetricKills => d.Kills,
                MetricTc => d.TcLevel,
                _ => d.Power,
            };

        var usable = Metrics.ToDictionary(m => m, m => rows.Count(r => Value(r, m) is not null));
        var plot = ChartBuilder.Build(
            [new ChartSeries(subject, rows.Select(r => new Point(r.Day, Value(r, metric))).ToList())],
            await MarkersAsync(uid, Today.AddDays(-days), ct),
            ChartSettings.Options(settings, minPoints, gapNote)
        );
        return new IntelChartVm("player-chart", title, subject, plot, days, gapNote, MetricTabs(path, metric, days, usable), RangeChips(path, metric, days, offered), "", "");
    }

    private async Task<IReadOnlyList<ChartMarker>> MarkersAsync(long uid, DateOnly from, CancellationToken ct)
    {
        if (!settings.Current(ChartSettings.ShowMarkers) || !await access.CanAsync("history.changes", ct))
            return [];
        var events = await Safe(() => feed.MarkersAsync(ChangeKinds.Player, uid, from, ct), []);
        events = await VisibleAsync(events, ct);
        return events.Select(e => new ChartMarker(e.Day, ProfileText.PlayerChange(l, e), "#change-" + e.Id.ToString(CultureInfo.InvariantCulture))).Where(m => m.Label.Length > 0).Take(40).ToList();
    }

    // ---- change feed and former names --------------------------------------------------------------------------------

    private async Task<ChangeFeedVm?> FeedAsync(long uid, ProfileOptions o, CancellationToken ct)
    {
        if (!await access.CanAsync("history.changes", ct))
            return null;
        try
        {
            var rows = await VisibleAsync(await feed.ForPlayerAsync(uid, null, o.ChangesShown + 1, ct), ct);
            var more = rows.Count > o.ChangesShown;
            var shown = rows.Take(o.ChangesShown).ToList();
            return new ChangeFeedVm(shown, more ? shown[^1].Id : null, false, settings.Current(ChangeSettings.KeepDays));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The change feed of a profile could not be loaded");
            return new ChangeFeedVm([], null, true, 0);
        }
    }

    /// <summary>One page of the feed for the "Show more" page: rows older than <paramref name="before"/> (null starts at the newest).</summary>
    public async Task<ChangeFeedVm?> FeedPageAsync(long uid, long? before, CancellationToken ct)
    {
        if (!await access.CanAsync("history.changes", ct))
            return null;
        var take = settings.Current(ProfileSettings.ChangesShown);
        var rows = await VisibleAsync(await Safe(() => feed.ForPlayerAsync(uid, before, take + 1, ct), []), ct);
        var shown = rows.Take(take).ToList();
        return new ChangeFeedVm(shown, rows.Count > take ? shown[^1].Id : null, false, settings.Current(ChangeSettings.KeepDays));
    }

    /// <summary>"Moved city" rows say where a player is, so they are drawn only for a visitor who may see the location (spec S4 §4.3).</summary>
    private async Task<IReadOnlyList<ChangeEventVm>> VisibleAsync(IReadOnlyList<ChangeEventVm> rows, CancellationToken ct) =>
        rows.Any(r => r.Kind == ChangeKinds.MovedCity) && !await access.CanAsync("player.location", ct) ? rows.Where(r => r.Kind != ChangeKinds.MovedCity).ToList() : rows;

    public Task<long?> UidOfAsync(long governorId, CancellationToken ct) => history.UidOfGovernorAsync(governorId, ct);

    private async Task<AkaNames> AkaAsync(long uid, string? currentName, ProfileOptions o, CancellationToken ct)
    {
        if (o.AkaShown <= 0)
            return new AkaNames([], 0);
        var retention = (await siteSettings.GetAsync(ct)).SnapshotRetentionDays;
        var from = retention > 0 ? Today.AddDays(-retention) : DateOnly.MinValue;
        var days = await Safe(() => history.PlayerAsync(uid, from, ct), []);
        return ProfileMath.Aka(HistoryMath.Renames(days.Select(d => (d.Day, d.Name)).ToList()), currentName, o.AkaShown);
    }
}
