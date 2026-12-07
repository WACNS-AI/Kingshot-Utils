using System.Globalization;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>Kingdom list, kingdom page and leaderboards, mapped from MightPulse. Activity fields are never read.</summary>
public sealed class KingdomService(
    IMightPulseClient client,
    IOptions<MightPulseOptions> options,
    Kingshot_Utils.Features.Images.ImageStore? images = null,
    ISettings? catalog = null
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

    /// <summary>
    /// The kingdom with its board totals, plus power concentration: the top governors (<c>kingdom.concentration_cutoffs</c>, default 1/10/20) of the
    /// <c>ranking.power_board_slug</c> board over the kingdom total <c>power</c>. A failing ranks call only hides that block.
    /// </summary>
    public async Task<PageResult<KingdomDetailsVm>> GetAsync(int kid, CancellationToken ct)
    {
        var result = await client.GetKingdomAsync(kid, includeBoards: true, ct: ct);
        if (result.Status != MightPulseStatus.Ok || result.Value?.Kingdom is null)
        {
            return PageResult.From(result, _ => (KingdomDetailsVm?)null);
        }

        var k = result.Value.Kingdom;
        PowerConcentration? concentration = null;
        SecondaryFetching? concentrationFetching = null;
        if (k.Power is > 0)
        {
            var ranks = await client.GetRanksAsync(kid, catalog.ValueOf(KingdomSettings.PowerBoardSlug), FetchLimit, ct: ct);
            if (ranks.Status == MightPulseStatus.Ok)
            {
                var board = ranks.Value?.Board ?? ranks.Value?.Boards?.FirstOrDefault();
                concentration = PowerConcentration.Compute(k.Power, board?.Rows?.Select(r => r.Score).ToList(), catalog.ValueOf(KingdomSettings.ConcentrationCutoffs));
            }
            else
            {
                // Still being fetched: the page says so and fills in. Any other failure keeps hiding the block.
                concentrationFetching = SecondaryFetching.From(ranks);
            }
        }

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
                Groups = BoardGroups.Resolve(catalog is null ? KingdomSettings.BoardGroups.DefaultOf() : catalog.Current(KingdomSettings.BoardGroups)),
                ConcentrationFetching = concentrationFetching,
                BoardTotals = (k.BoardTotals ?? [])
                    .Where(t => !string.IsNullOrEmpty(t.Key))
                    .Select(t => new BoardTotalVm(t.Key!, t.Total))
                    .ToList(),
            }
        );
    }

    /// <summary>An unknown slug is InvalidRequest and no API call is made.</summary>
    public async Task<PageResult<BoardVm>> GetBoardAsync(int kid, string slug, CancellationToken ct)
    {
        var info = LeaderboardCatalog.All.FirstOrDefault(b => string.Equals(b.Slug, slug, StringComparison.Ordinal));
        if (info is null)
            return PageResult.Invalid<BoardVm>();

        var result = await client.GetRanksAsync(kid, info.Slug, FetchLimit, ct: ct);
        return PageResult.From(result, dto => MapBoard(kid, info, dto));
    }

    private BoardVm? MapBoard(int kid, LeaderboardInfo info, RanksDto dto)
    {
        var board = dto.Board ?? dto.Boards?.FirstOrDefault(b => b.Key == info.Slug) ?? dto.Boards?.FirstOrDefault();
        if (board?.Rows is null)
            return null;

        var rows = board
            .Rows.Take(catalog.ValueOf(KingdomSettings.BoardRowsShown))
            .Select(r =>
            {
                var tag = info.IsAllianceBoard ? r.Abbr : r.AllianceAbbr;
                return new BoardRowVm
                {
                    Rank = r.Rank,
                    Score = r.Score,
                    Tag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
                    Aid = r.Aid,
                    Name = info.IsAllianceBoard ? r.Name : r.NickName,
                    GovernorId = r.GovernorId?.ToString(CultureInfo.InvariantCulture),
                    LeaderName = r.LeaderName,
                    MemberCount = r.MemberCount,
                    FlagUrl = Img(r.FlagUrl),
                    AvatarUrl = Img(r.AvatarUrl),
                    Kid = (int)(r.Kid ?? kid),
                    ColourIndex = AllianceColour.Index(r.Aid, tag),
                };
            })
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
