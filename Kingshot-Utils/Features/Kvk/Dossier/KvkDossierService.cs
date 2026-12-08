using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Sensitive;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>What the dossier action shows: the matchup's own result (status, freshness, empty states) and the dossier when there is one.</summary>
public sealed record KvkDossierResult(PageResult<KvkVm> Matchup, KvkDossierVm? Dossier);

/// <summary>
/// The opponent dossier (spec S5 4.3 and 6.4). It spends no call of its own: the matchup comes from <see cref="KvkService.GetAsync"/>, which
/// already fetches both kingdoms (with their boards) for the head-to-head, so the two kingdom reads here are cache hits of the same resources.
/// Everything else is stored data: the insight engine's series, the stored player copies (one <c>IN</c> read) and the town-centre snapshots.
/// Opted-out players are masked on the boards (<see cref="PrivacySurface.Board"/>) and dropped from who to hit (<see cref="PrivacySurface.Target"/>).
/// Shield fields are read only through <see cref="ISensitiveData"/> and only after the <c>kvk.shield-status</c> grant: without it they never
/// enter the model.
/// </summary>
[ListsPlayers(PrivacySurface.Board)]
[ListsPlayers(PrivacySurface.Target)]
public sealed class KvkDossierService(
    KvkService kvk,
    IMightPulseClient client,
    StoredResourceStore store,
    IInsightEngine insights,
    IPlayerPrivacy privacy,
    ISensitiveData sensitive,
    IAccessService access,
    ISettings settings,
    KvkTownCenterReader townCenters,
    ILogger<KvkDossierService> log,
    TimeProvider? time = null
)
{
    public const string ShieldFeature = "kvk.shield-status";

    public async Task<KvkDossierResult> GetAsync(int kid, CancellationToken ct)
    {
        var page = await kvk.GetAsync(kid, ct);
        if (page.Status != MightPulseStatus.Ok || page.Model is not { } m)
            return new KvkDossierResult(page, null);

        var vm = new KvkDossierVm
        {
            Kid = kid,
            Name = m.Name,
            OpponentKid = m.OpponentKid,
            OpponentName = m.OpponentName,
            Season = m.Season,
            Stage = m.Stage,
            Bye = m.Bye || m.OpponentKid is null,
            Matchup = m,
        };
        if (m.OpponentKid is not { } opp || opp == kid)
            return new KvkDossierResult(page, vm);

        var now = (time ?? TimeProvider.System).GetUtcNow();

        // The same two resources the matchup page just read: answered from the resilient client's cache or the stored copy.
        var homeCall = client.GetKingdomAsync(kid, ct: ct);
        var oppCall = client.GetKingdomAsync(opp, ct: ct);
        await Task.WhenAll(homeCall, oppCall);
        var home = Ok(await homeCall);
        var them = Ok(await oppCall);

        var powerSlug = settings.Current(KingdomSettings.PowerBoardSlug);
        var growthDays = settings.Current(KvkDossierSettings.GrowthDays);

        vm = vm with
        {
            OpponentLoaded = them is not null,
            OpponentPowerRank = them?.Kingdom?.PowerRank,
            OpponentAsOf = them is null ? null : (await oppCall).DataTime,
            Growth = await GrowthAsync(kid, opp, growthDays, ct),
        };

        // Alliances: the opponent's alliance power board, each with its stored growth.
        if (them is not null)
        {
            var powerBoard = Board(them, "alliance_power");
            var shown = settings.Current(KvkDossierSettings.AlliancesShown);
            var growth = new Dictionary<string, double?>(StringComparer.Ordinal);
            foreach (
                var tag in (powerBoard ?? [])
                    .OrderBy(r => r.Rank)
                    .Where(r => !string.IsNullOrWhiteSpace(r.Abbr))
                    .Take(shown)
                    .Select(r => r.Abbr!)
            )
                growth[tag] = await AllianceGrowthAsync(opp, tag, growthDays, ct);
            vm = vm with
            {
                Alliances = KvkDossierMath.Alliances(
                    powerBoard,
                    Board(them, "alliance_kills"),
                    them.Kingdom?.Power,
                    shown,
                    t => growth.GetValueOrDefault(t)
                ),
            };
        }

        // Shield grant and the who-to-hit gate. Without the grant no shield field is read or kept.
        var grants = await sensitive.GrantsAsync(ShieldFeature, ct);
        var targetsGate = await access.GateAsync(ShieldFeature, ct);
        vm = vm with
        {
            ShieldShown = grants.ShieldBurn,
            TargetsGate = grants.ShieldBurn ? new FeatureGate.Allowed() : targetsGate.AsNotice(),
        };

        if (them is not null)
        {
            var players = await PlayersAsync(Board(them, powerSlug), grants, now, ct);
            var playersShown = settings.Current(KvkDossierSettings.PlayersShown);
            vm = vm with
            {
                Players = players
                    .Take(playersShown)
                    .Select(p => new DossierPlayerVm(p, grants.ShieldBurn ? KvkDossierMath.ChipOf(p.Shield, now) : null))
                    .ToList(),
            };

            if (grants.ShieldBurn)
            {
                var rules = new TargetRules(
                    settings.Current(KvkDossierSettings.TargetPool),
                    (long)Math.Min(long.MaxValue, settings.Current(KvkDossierSettings.TargetMinPower)),
                    settings.Current(KvkDossierSettings.TargetMaxAgeMinutes),
                    settings.Current(KvkDossierSettings.TargetsShown),
                    settings.Current(KvkDossierSettings.ShowBurning)
                );
                // Who to hit drops every opted-out player, whatever the board surface does.
                var pool = await privacy.FilterAsync(players, p => new PlayerRef(p.GovernorId, Text(p.Uid)), PrivacySurface.Target, ct);
                var targets = KvkTargets.Select(pool.Where(p => !p.Hidden).ToList(), rules, now);
                vm = vm with
                {
                    Targets = targets,
                    TargetsAsOf = targets.Confirmed.Select(t => t.CopyTime).Where(t => t is not null).DefaultIfEmpty(null).Min(),
                };
            }
        }

        vm = vm with
        {
            UsComposition = await CompositionAsync(kid, home, powerSlug, now, ct),
            ThemComposition = await CompositionAsync(opp, them, powerSlug, now, ct),
        };
        return new KvkDossierResult(page, vm);
    }

    private static KingdomDetailDto? Ok(MightPulseResult<KingdomDetailDto> r) => r.Status == MightPulseStatus.Ok ? r.Value : null;

    private static IReadOnlyList<RankRowDto>? Board(KingdomDetailDto? k, string slug) =>
        k?.Boards?.FirstOrDefault(b => string.Equals(b.Key, slug, StringComparison.Ordinal))?.Rows;

    private static string? Text(long? n) => n?.ToString(CultureInfo.InvariantCulture);

    private async Task<DossierGrowthVm> GrowthAsync(int kid, int opp, int days, CancellationToken ct)
    {
        var us = await insights.KingdomAsync(kid, ct);
        var them = await insights.KingdomAsync(opp, ct);
        static IReadOnlyList<History.Point> Power(KingdomInsight k) =>
            k.Series.FirstOrDefault(s => s.Metric == InsightEngine.Power)?.Spark ?? [];
        return KvkDossierMath.Growth(
            Power(us),
            Power(them),
            days,
            (double)settings.Current(KvkDossierSettings.GrowthSimilarPoints),
            settings.Current(KvkDossierSettings.GrowthMinDays)
        );
    }

    private async Task<double?> AllianceGrowthAsync(int kid, string tag, int days, CancellationToken ct)
    {
        var a = await insights.AllianceAsync(kid, tag, ct);
        return a.Series.FirstOrDefault(s => s.Metric == InsightEngine.Power) is { } s ? KvkDossierMath.Change(s.Spark, days)?.Pct : null;
    }

    /// <summary>
    /// The power board's rows as dossier players: opted-out rows masked (or dropped, as the Board surface says), and each named row joined to its
    /// stored player copy for the town-centre level and, with the grant only, its shield state as of the copy.
    /// </summary>
    private async Task<IReadOnlyList<DossierPlayer>> PlayersAsync(
        IReadOnlyList<RankRowDto>? board,
        SensitiveGrants grants,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var need = Math.Max(
            settings.Current(KvkDossierSettings.PlayersShown),
            grants.ShieldBurn ? settings.Current(KvkDossierSettings.TargetPool) : 0
        );
        var rows = (board ?? []).OrderBy(r => r.Rank).Take(Math.Min(need, StoredResourceStore.MaxManyKeys)).ToList();
        var kept = await privacy.FilterAsync(rows, r => new PlayerRef(Text(r.GovernorId), Text(r.Uid)), PrivacySurface.Board, ct);

        var hidden = new HashSet<RankRowDto>();
        foreach (var r in kept)
            if (await privacy.IsOptedOutAsync(r.GovernorId, r.Uid, ct))
                hidden.Add(r);

        var keys = kept.Where(r => !hidden.Contains(r) && r.GovernorId is not null)
            .Select(r => new PlayerResource(Text(r.GovernorId)!, PlayerIdType.GovernorId).Key)
            .ToList();
        IReadOnlyDictionary<string, StoredCopy> copies;
        try
        {
            copies = await store.GetManyAsync(keys, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Stored player copies for the KvK dossier could not be read");
            copies = new Dictionary<string, StoredCopy>();
        }

        var result = new List<DossierPlayer>(kept.Count);
        foreach (var r in kept)
        {
            if (hidden.Contains(r))
            {
                result.Add(new DossierPlayer(r.Rank, null, null, null, null, r.Score, null, true));
                continue;
            }

            var gid = Text(r.GovernorId);
            PlayerDto? dto = null;
            StoredCopy? copy = null;
            if (
                gid is not null
                && copies.TryGetValue(new PlayerResource(gid, PlayerIdType.GovernorId).Key, out copy)
                && copy.Status == MightPulseStatus.Ok
            )
                dto = Parse(copy.Json);
            var shield = grants.ShieldBurn && dto?.Player is { } p ? sensitive.ShieldOf(p, grants, now, copy!.DataTime) : null;
            result.Add(
                new DossierPlayer(
                    r.Rank,
                    r.Uid,
                    gid,
                    r.NickName,
                    r.AllianceAbbr,
                    r.Score,
                    dto?.TownCenterLevel,
                    false,
                    shield,
                    shield is null ? null : copy!.DataTime
                )
            );
        }

        return result;
    }

    private PlayerDto? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<PlayerDto>(json, MightPulseJson.Options);
        }
        catch (JsonException ex)
        {
            log.LogWarning(ex, "A stored player copy for the KvK dossier could not be read");
            return null;
        }
    }

    private async Task<DossierCompositionVm> CompositionAsync(
        int kid,
        KingdomDetailDto? k,
        string powerSlug,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var power = k?.Kingdom?.Power;
        var scores = (Board(k, powerSlug) ?? []).Select(r => r.Score).ToList();
        var alliances = (Board(k, "alliance_power") ?? []).Select(r => r.Score).ToList();
        var spreadTop = settings.Current(KvkDossierSettings.SpreadAlliances);

        IReadOnlyList<TrackedLevel> tracked = [];
        try
        {
            var from = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-settings.Current(InsightSettings.PercentileSampleDays));
            tracked = await townCenters.LatestAsync(kid, from, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Town-centre levels for the KvK dossier could not be read");
        }

        var optedOut = await privacy.OptedOutGovernorIdsAsync(ct);
        var levels = tracked
            .Where(t => t.GovernorId is not { } g || !optedOut.Contains(g.ToString(CultureInfo.InvariantCulture)))
            .Select(t => t.TcLevel);
        var (divisions, top, counted) = KvkDossierMath.TownCenters(
            levels,
            settings.Current(AllianceSettings.TcBucketBounds),
            settings.Current(KvkDossierSettings.TcLevelsShown)
        );
        return new DossierCompositionVm(
            kid,
            KvkDossierMath.Concentration(power, scores, settings.Current(KvkDossierSettings.ConcentrationTops)),
            spreadTop,
            KvkDossierMath.Spread(power, alliances, spreadTop),
            divisions,
            top,
            counted,
            k?.Kingdom?.PlayerCount
        );
    }
}
