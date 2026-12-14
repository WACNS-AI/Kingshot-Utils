using System.Data.Common;
using System.Globalization;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>Kingdom list, kingdom page and leaderboards, mapped from MightPulse. Activity fields are never read.</summary>
public sealed class KingdomService(
    IMightPulseClient client,
    IOptions<MightPulseOptions> options,
    Kingshot_Utils.Features.Images.ImageStore? images = null,
    ISettings? catalog = null,
    IInsightEngine? insights = null,
    KvkTownCenterReader? townCenters = null,
    IKvkOpponent? opponents = null,
    IPlayerPrivacy? privacy = null,
    ILogger<KingdomService>? log = null,
    TimeProvider? time = null,
    Kingshot_Utils.Features.History.HistoryStore? history = null
)
{
    /// <summary>The most rows one ranks call returns (the API's own maximum); a guard rail, not a rule. How many rows show is <c>kingdom.board_rows_shown</c>.</summary>
    private const int FetchLimit = ResilientMightPulseClient.RanksLimit;

    private readonly Uri _assetOrigin = ApiAssetUrl.Origin(options.Value);

    /// <summary>Our own /img/ link for a game image (stored in the database), never the source URL.</summary>
    private string? Img(string? url) =>
        images is null ? ApiAssetUrl.Resolve(url, _assetOrigin) : images.Local(ApiAssetUrl.Resolve(url, _assetOrigin));

    /// <summary>One API page of kingdoms. The API orders them; the total comes from the API count, or from its page count.</summary>
    public async Task<PageResult<Paged<KingdomListItemVm>>> ListAsync(PageRequest request, CancellationToken ct)
    {
        var result = await client.GetKingdomsAsync(request.Page, request.Size, ct: ct);
        return PageResult.From(
            result,
            dto =>
            {
                var items = (dto.Kingdoms ?? [])
                    .Where(k => k.Kid is > 0)
                    .Select(k => new KingdomListItemVm(
                        (int)k.Kid!.Value,
                        k.Name,
                        Img(k.BannerUrl),
                        k.Power,
                        k.PlayerCount,
                        k.AllianceCount,
                        k.PowerRank
                    ))
                    .ToList();
                var total = dto.Count ?? (long)(dto.Pages ?? 1) * request.Size;
                return Paged<KingdomListItemVm>.Of(items, total, request);
            }
        );
    }

    /// <summary>The alliance and player boards the top lists read. They are in the one kingdom read, so the page makes no call for them.</summary>
    public const string TopAllianceSlug = "alliance_power";
    public const string TopPlayerSlug = "personal_power";

    /// <summary>
    /// The kingdom page's data from one kingdom read (<c>?include=boards</c>): totals, the top alliances and players, the power
    /// concentration (the <c>ranking.power_board_slug</c> board over the kingdom total <c>power</c>), the power composition, health verdicts,
    /// the KvK opponent and the town-centre divisions of the stored players. Only the last three read anything else, and a failure in
    /// any of them leaves that block out without failing the page.
    /// </summary>
    public async Task<PageResult<KingdomDetailsVm>> GetAsync(int kid, CancellationToken ct, bool withVerdicts = true)
    {
        var result = await client.GetKingdomAsync(kid, includeBoards: true, ct: ct);
        if (result.Status != MightPulseStatus.Ok || result.Value?.Kingdom is null)
        {
            return PageResult.From(result, _ => (KingdomDetailsVm?)null);
        }

        var detail = result.Value;
        var k = detail.Kingdom!;
        var boards = detail.Boards ?? [];

        var powerRows = RowsOf(boards, catalog.ValueOf(KingdomSettings.PowerBoardSlug));
        var concentration = PowerConcentration.Compute(k.Power, powerRows.Select(r => r.Score).ToList(), catalog.ValueOf(KingdomSettings.ConcentrationCutoffs));
        var ringTop = catalog.ValueOf(KingdomSettings.ConcentrationRingTop);
        var ringShare = PowerConcentration.TopShare(k.Power, powerRows.Select(r => r.Score).ToList(), ringTop);

        var allianceInfo = LeaderboardCatalog.All.First(b => b.Slug == TopAllianceSlug);
        var playerInfo = LeaderboardCatalog.All.First(b => b.Slug == TopPlayerSlug);
        var topAlliances = MapRows(kid, allianceInfo, RowsOf(boards, TopAllianceSlug), catalog.ValueOf(KingdomSettings.TopAlliancesShown));
        var topPlayers = MapRows(kid, playerInfo, RowsOf(boards, TopPlayerSlug), catalog.ValueOf(KingdomSettings.TopPlayersShown));
        // The board surface: an opted-out player is masked or dropped as the visitor's setting says, the same as on the board page.
        if (privacy is not null)
            topPlayers = (await privacy.FilterAsync(topPlayers, r => PlayerRef.OfGovernor(r.GovernorId), PrivacySurface.Board, ct)).ToList();

        var composition = PowerComposition.Build(k, catalog.ValueOf(KingdomSettings.CompositionParts));
        var insight = await InsightAsync(kid, withVerdicts, ct);
        var opponent = await OpponentAsync(kid, ct);
        var divisions = await DivisionsAsync(kid, ct);

        return PageResult.From(
            result,
            _ => new KingdomDetailsVm
            {
                Kid = kid,
                Name = k.Name,
                BannerUrl = Img(k.BannerUrl),
                Power = k.Power,
                PowerRank = k.PowerRank,
                ActivityRank = k.ActivityRank,
                PlayerCount = k.PlayerCount,
                Located = k.Located,
                Active7d = k.Active7d,
                Active30d = k.Active30d,
                AllianceCount = k.AllianceCount,
                GovPower = k.GovPower,
                AlliancePower = k.AlliancePower,
                AvgPower = k.AvgPower,
                Kills = k.Kills,
                AllianceKills = k.AllianceKills,
                PowerGain7d = k.PowerGain7d,
                TcPushers7d = k.TcPushers7d,
                AgeDays = k.AgeDays,
                OpenedOn = k.OpenedOn,
                Health = k.Health,
                Concentration = concentration,
                Ring = ringShare is { } share ? new ConcentrationRing(ringTop, share) : null,
                Groups = BoardGroups.Resolve(catalog is null ? KingdomSettings.BoardGroups.DefaultOf() : catalog.Current(KingdomSettings.BoardGroups)),
                BoardTotals = (k.BoardTotals ?? [])
                    .Where(t => !string.IsNullOrEmpty(t.Key))
                    .Select(t => new BoardTotalVm(t.Key!, t.Total))
                    .ToList(),
                TopAlliances = topAlliances,
                TopPlayers = topPlayers,
                Composition = composition.Parts,
                MissingParts = composition.Missing,
                CompositionTotal = composition.Total,
                Verdicts = insight?.Verdicts ?? [],
                VerdictStatus = insight?.Status ?? InsightStatus.NoData,
                VerdictDays = insight?.Coverage.Points ?? 0,
                Opponent = opponent,
                Divisions = divisions.Divisions,
                DivisionsCounted = divisions.Counted,
            }
        );
    }

    private static IReadOnlyList<RankRowDto> RowsOf(IReadOnlyList<RankBoardDto> boards, string slug) =>
        boards.FirstOrDefault(b => string.Equals(b.Key, slug, StringComparison.Ordinal))?.Rows ?? [];

    /// <summary>The first <paramref name="take"/> rows of a board, mapped as the board page maps them.</summary>
    private List<BoardRowVm> MapRows(int kid, LeaderboardInfo info, IReadOnlyList<RankRowDto> rows, int take) =>
        rows.OrderBy(r => r.Rank).Take(take).Select(r => ToRow(kid, info, r)).ToList();

    private BoardRowVm ToRow(int kid, LeaderboardInfo info, RankRowDto r, IReadOnlySet<string>? removedNames = null)
    {
        var leaderRemoved = info.IsAllianceBoard && r.LeaderName is { } leader && removedNames?.Contains(leader.Trim()) == true;
        var tag = info.IsAllianceBoard ? r.Abbr : r.AllianceAbbr;
        return new BoardRowVm
        {
            Rank = r.Rank,
            Score = r.Score,
            Tag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
            Aid = r.Aid,
            Name = info.IsAllianceBoard ? r.Name : r.NickName,
            GovernorId = r.GovernorId?.ToString(CultureInfo.InvariantCulture),
            LeaderName = leaderRemoved ? null : r.LeaderName,
            LeaderRemoved = leaderRemoved,
            MemberCount = r.MemberCount,
            FlagUrl = Img(r.FlagUrl),
            AvatarUrl = Img(r.AvatarUrl),
            Kid = (int)(r.Kid ?? kid),
            ColourIndex = AllianceColour.Index(r.Aid, tag),
        };
    }

    /// <summary>
    /// The insight engine's kingdom read (stored snapshots only), or null when the visitor may not see verdicts (<c>insights.verdicts</c>),
    /// the engine is missing, or the store cannot be read.
    /// </summary>
    private async Task<KingdomInsight?> InsightAsync(int kid, bool wanted, CancellationToken ct)
    {
        if (!wanted || insights is null)
            return null;
        try
        {
            return await insights.KingdomAsync(kid, ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "Kingdom verdicts could not be read for kingdom {Kid}", kid);
            return null;
        }
    }

    /// <summary>The KvK pairing of the kingdom, or null (no pairing, or the pairings table cannot be read).</summary>
    private async Task<KvkOpponentInfo?> OpponentAsync(int kid, CancellationToken ct)
    {
        if (opponents is null)
            return null;
        try
        {
            return await opponents.ForAsync(kid, ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "The KvK pairing could not be read for kingdom {Kid}", kid);
            return null;
        }
    }

    /// <summary>Town-centre divisions of the kingdom's stored players (opted-out players dropped), highest division first.</summary>
    private async Task<(IReadOnlyList<DossierDivision> Divisions, int Counted)> DivisionsAsync(int kid, CancellationToken ct)
    {
        if (townCenters is null)
            return ([], 0);
        try
        {
            var from = DateOnly.FromDateTime((time ?? TimeProvider.System).GetUtcNow().UtcDateTime).AddDays(-catalog.ValueOf(InsightSettings.PercentileSampleDays));
            var tracked = await townCenters.LatestAsync(kid, from, ct);
            IReadOnlySet<string> optedOut = privacy is null ? new HashSet<string>() : await privacy.OptedOutGovernorIdsAsync(ct);
            var levels = tracked
                .Where(t => t.GovernorId is not { } g || !optedOut.Contains(g.ToString(CultureInfo.InvariantCulture)))
                .Select(t => t.TcLevel);
            var (divisions, _, counted) = KvkDossierMath.TownCenters(levels, catalog.ValueOf(AllianceSettings.TcBucketBounds), 0);
            return (divisions, counted);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "Town-centre levels could not be read for kingdom {Kid}", kid);
            return ([], 0);
        }
    }

    /// <summary>An unknown slug is InvalidRequest and no API call is made.</summary>
    public async Task<PageResult<BoardVm>> GetBoardAsync(int kid, string slug, CancellationToken ct)
    {
        var info = LeaderboardCatalog.All.FirstOrDefault(b => string.Equals(b.Slug, slug, StringComparison.Ordinal));
        if (info is null)
            return PageResult.Invalid<BoardVm>();

        var result = await client.GetRanksAsync(kid, info.Slug, FetchLimit, ct: ct);
        var removedNames = info.IsAllianceBoard && result.Status == MightPulseStatus.Ok ? await RemovedNamesAsync(ct) : null;
        return PageResult.From(result, dto => MapBoard(kid, info, dto, removedNames));
    }

    /// <summary>
    /// The stored nicknames of opted-out players. The API's alliance rows name the leader without a governor ID, so the name is the only
    /// thing to check them by. Null when it cannot be read (logged).
    /// </summary>
    private async Task<IReadOnlySet<string>?> RemovedNamesAsync(CancellationToken ct)
    {
        if (privacy is null || history is null)
            return null;
        try
        {
            var ids = await privacy.OptedOutGovernorIdsAsync(ct);
            var parsed = ids.Select(i => long.TryParse(i, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : (long?)null)
                .Where(v => v is not null)
                .Select(v => v!.Value)
                .ToList();
            return await history.NamesOfGovernorsAsync(parsed, ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "The opted-out player names could not be read for the alliance board");
            return null;
        }
    }

    private BoardVm? MapBoard(int kid, LeaderboardInfo info, RanksDto dto, IReadOnlySet<string>? removedNames = null)
    {
        var board = dto.Board ?? dto.Boards?.FirstOrDefault(b => b.Key == info.Slug) ?? dto.Boards?.FirstOrDefault();
        if (board?.Rows is null)
            return null;

        var rows = board
            .Rows.Take(catalog.ValueOf(KingdomSettings.BoardRowsShown))
            .Select(r => ToRow(kid, info, r, removedNames))
            .ToList();

        return new BoardVm
        {
            Kid = kid,
            Slug = info.Slug,
            IsAllianceBoard = info.IsAllianceBoard,
            CapturedAt = board.CapturedAt is { } t ? DateTimeOffset.FromUnixTimeMilliseconds((long)(t * 1000)) : null,
            Rows = rows,
        };
    }
}
