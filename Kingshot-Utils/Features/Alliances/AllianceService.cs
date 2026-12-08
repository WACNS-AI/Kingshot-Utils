using System.Globalization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>Alliance details, roster and comparison, mapped from MightPulse. Activity fields are never read.</summary>
public sealed class AllianceService(
    IMightPulseClient client,
    IOptions<MightPulseOptions> options,
    Kingshot_Utils.Features.Images.ImageStore? images = null,
    Kingshot_Utils.Settings.ISettings? catalog = null
)
{
    private readonly Uri _assetOrigin = ApiAssetUrl.Origin(options.Value);

    /// <summary>Our own /img/ link for a game image (stored in the database), never the source URL.</summary>
    private string? Img(string? url) => images is null ? ApiAssetUrl.Resolve(url, _assetOrigin) : images.Local(ApiAssetUrl.Resolve(url, _assetOrigin));

    public async Task<PageResult<AllianceDetailsVm>> GetAsync(int kid, string tag, CancellationToken ct)
    {
        var result = await client.GetAllianceAsync(kid, tag, AllianceIncludes.Info | AllianceIncludes.Roster, ct: ct);
        return PageResult.From(result, dto => Map(kid, tag, dto));
    }

    /// <summary>Two calls (one per side). A failing side makes the whole page that side's problem.</summary>
    public async Task<PageResult<AllianceCompareVm>> CompareAsync((int kid, string tag) a, (int kid, string tag) b, CancellationToken ct)
    {
        var taskA = GetAsync(a.kid, a.tag, ct);
        var taskB = GetAsync(b.kid, b.tag, ct);
        var (pa, pb) = (await taskA, await taskB);

        var stale = pa.IsStale || pb.IsStale;
        var age = Max(pa.AgeSeconds, pb.AgeSeconds);
        var retry = pa.RetryAfter is { } ra && pb.RetryAfter is { } rb ? (ra > rb ? ra : rb) : pa.RetryAfter ?? pb.RetryAfter;

        if (pa.Model is not { } ma || pb.Model is not { } mb)
        {
            // Everything about the result comes from the same side, the one that is not ready: its status, error code, retry delay
            // and resource key, so a "fetching" notice polls the key that is still being fetched.
            var side = pa.Model is null ? pa : pb;
            return new(side.Status, null, side.IsStale, side.AgeSeconds, side.RetryAfter, side.ResourceKey, side.DataTime, side.ErrorCode);
        }

        return new(MightPulseStatus.Ok, AllianceCompare.Build(ma, mb, catalog.ValueOf(AllianceSettings.TcBucketBounds), catalog.ValueOf(AllianceSettings.PowerBandCount)), stale, age, retry, pa.ResourceKey, pa.DataTime,
            SavedCopyPolicy.OldestCode((pa.ErrorCode, pa.AgeSeconds), (pb.ErrorCode, pb.AgeSeconds)));
    }

    private static int? Max(int? x, int? y) =>
        x is null ? y
        : y is null ? x
        : Math.Max(x.Value, y.Value);

    private AllianceDetailsVm? Map(int kid, string requestedTag, AllianceDto dto)
    {
        var info = dto.Info;
        var members = dto.Roster;
        if (info is null && (members is null || members.Count == 0))
            return null;

        var roster = (members ?? [])
            .Where(m => m.GovernorId is not null)
            .Select(m => new AllianceMemberVm(
                m.GovernorId!.Value.ToString(CultureInfo.InvariantCulture),
                m.NickName,
                m.Power,
                m.TownCenterLevel,
                m.Kills,
                m.AllianceRank,
                m.AllianceRankLabel,
                Img(m.AvatarUrl)
            ))
            .ToList();

        var abbr = string.IsNullOrWhiteSpace(info?.Abbr) ? null : info.Abbr.Trim();
        var tag = abbr ?? (string.IsNullOrWhiteSpace(dto.Tag) ? requestedTag : dto.Tag.Trim());
        var aid = info?.Aid ?? dto.Aid;

        return new AllianceDetailsVm
        {
            Kid = (int)(info?.Kid ?? dto.Kid ?? kid),
            Tag = tag,
            Aid = aid,
            Name = info?.Name,
            Power = info?.Power,
            MemberCount = info?.Count ?? dto.MemberCount ?? (roster.Count > 0 ? roster.Count : null),
            LeaderName = info?.LeaderName,
            LeaderGovernorId = info?.LeaderGovernorId?.ToString(CultureInfo.InvariantCulture),
            FlagUrl = Img(info?.FlagUrl),
            PowerRank = info?.PowerRank,
            ColourIndex = AllianceColour.Index(aid, requestedTag),
            Roster = roster,
        };
    }
}
