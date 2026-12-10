using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Players;

/// <summary>Player profile and comparison, mapped from MightPulse into view models. Activity fields are never read.</summary>
public sealed class PlayerService(
    IMightPulseClient client,
    IOptions<MightPulseOptions> options,
    Kingshot_Utils.Features.Images.ImageStore? images = null,
    Kingshot_Utils.Features.Sensitive.ISensitiveData? sensitive = null,
    TimeProvider? time = null
)
{
    private readonly Uri _assetOrigin = ApiAssetUrl.Origin(options.Value);

    /// <summary>Our own /img/ link for a game image (stored in the database), never the source URL.</summary>
    private string? Img(string? url) => images is null ? ApiAssetUrl.Resolve(url, _assetOrigin) : images.Local(ApiAssetUrl.Resolve(url, _assetOrigin));

    private readonly Kingshot_Utils.Features.Sensitive.ISensitiveData _sensitive = sensitive ?? new Kingshot_Utils.Features.Sensitive.SensitiveData();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// The profile model. Location and shield or burn are removed here, before any view exists, unless <paramref name="grants"/> allows them
    /// (no grants means none). The shield state is computed from the stored copy's time.
    /// </summary>
    public async Task<PageResult<PlayerProfileVm>> GetProfileAsync(string governorId, CancellationToken ct, Kingshot_Utils.Features.Sensitive.SensitiveGrants? grants = null)
    {
        var g = grants ?? Kingshot_Utils.Features.Sensitive.SensitiveGrants.None;
        var result = await client.GetPlayerAsync(governorId, PlayerIncludes.All, ct: ct);
        return PageResult.From(result, dto => MapProfile(governorId, dto, g));
    }

    public async Task<PageResult<PlayerCompareVm>> CompareAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return PageResult.Invalid<PlayerCompareVm>();

        var result = await client.GetPlayersAsync(ids, PlayerIncludes.Base | PlayerIncludes.Ranks, ct: ct);
        var page = PageResult.From(result, batch => MapCompare(ids, batch));
        if (page.Model is null || result.Value is not { } value)
            return page;

        // The batch envelope carries no freshness of its own; each player does.
        var players = value.Players ?? [];
        var stale = page.IsStale || players.Any(p => p.Fresh == false);
        var age = page.AgeSeconds ?? players.Select(p => p.AgeSeconds).Max();
        var retry = page.RetryAfter ?? (value.RetryAfter is { } s ? TimeSpan.FromSeconds(s) : null);
        return page with { IsStale = stale, AgeSeconds = age, RetryAfter = retry };
    }

    private PlayerProfileVm? MapProfile(string requestedId, PlayerDto dto, Kingshot_Utils.Features.Sensitive.SensitiveGrants grants)
    {
        if (dto.Player is not { } raw)
            return null;

        var asOf = dto.CachedAtUtc is { } cached ? new DateTimeOffset(DateTime.SpecifyKind(cached, DateTimeKind.Utc)) : (DateTimeOffset?)null;
        var shield = _sensitive.ShieldOf(raw, grants, _time.GetUtcNow(), asOf);
        var p = _sensitive.Redact(raw, grants);

        return new PlayerProfileVm
        {
            GovernorId = (p.GovernorId ?? dto.GovernorId)?.ToString(CultureInfo.InvariantCulture) ?? requestedId,
            Uid = dto.Uid ?? p.Uid,
            NickName = p.NickName,
            Kid = p.Kid,
            AvatarUrl = Img(p.AvatarUrl),
            Alliance = MapAlliance(p.Alliance),
            Power = p.Power,
            Kills = p.Kills,
            TownCenterLevel = p.TownCenterLevel,
            Vip = p.Vip,
            Office = p.Office,
            Language = p.Language,
            X = p.X,
            Y = p.Y,
            Shield = shield,
            Ranks = MapRanks(dto.Ranks),
            Heroes = (dto.Heroes ?? []).OrderBy(h => h.Position ?? int.MaxValue).Select(MapHero).ToList(),
            GovGear = dto.GovGear is { } g
                ? new GovGearVm(
                    g.Hidden == true,
                    g.Hidden == true ? [] : (g.Items ?? []).Select(MapGovGearItem).OfType<GovGearItemVm>().ToList()
                )
                : null,
        };
    }

    private static PlayerAllianceVm? MapAlliance(PlayerAllianceDto? a) =>
        string.IsNullOrWhiteSpace(a?.Abbr) ? null : new PlayerAllianceVm(a.Abbr.Trim(), a.Name, a.RankLabel);

    private static IReadOnlyList<PlayerRankRowVm> MapRanks(PlayerRanksDto? r)
    {
        if (r is null)
            return [];
        if (r.Leaderboards is { Count: > 0 } boards)
        {
            return boards
                .Select(b => new PlayerRankRowVm(
                    LeaderboardCatalog.SlugForRankType(b.RankType),
                    b.Name,
                    b.Value,
                    b.ValueLabel,
                    b.KingdomRank
                ))
                .ToList();
        }

        // Older or partial responses: fall back to the fixed rank fields.
        return new[]
        {
            new PlayerRankRowVm("personal_power", null, r.Power, null, r.PowerRank),
            new PlayerRankRowVm("kills", null, r.Kills, null, r.KillsRank),
            new PlayerRankRowVm("town_center", null, r.TownCenterLevel, null, r.TownCenterRank),
            new PlayerRankRowVm("migrant_score", null, r.MigrantScore, null, r.MigrantRank),
            new PlayerRankRowVm("mystic_trial", null, r.MysticTrial, null, r.MysticRank),
        }
            .Where(row => row.Value is not null || row.KingdomRank is not null)
            .ToList();
    }

    private HeroVm MapHero(HeroDto h) =>
        new(
            h.Name,
            Img(h.Icon),
            h.Level,
            h.Stars,
            (h.SkillLevels ?? []).Select(s => s.Level).ToList(),
            h.ExclusiveGear is { } ex ? new ExclusiveGearVm(ex.Name, ex.Level ?? h.ExclusiveGearLevel) : null,
            (h.Gear ?? [])
                .OrderBy(g => g.Sid ?? int.MaxValue)
                .Select(g => new HeroGearVm(
                    g.Slot,
                    g.Name,
                    g.EnhancementLevel ?? g.GearLevel,
                    g.RefineLevel,
                    g.QualityLabel,
                    g.Red == true
                ) { Quality = g.Quality })
                .ToList()
        )
        {
            Power = h.Power,
            Quality = h.Quality,
            SourceIconUrl = ApiAssetUrl.Resolve(h.Icon, _assetOrigin),
        };

    /// <summary>Visible governor gear has not been recorded yet, so items are read field by field and skipped if unusable.</summary>
    private static GovGearItemVm? MapGovGearItem(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        var name = Text(e, "name");
        var slot = Text(e, "slot");
        if (name is null && slot is null)
            return null;
        return new GovGearItemVm(name, slot, Int(e, "level") ?? Int(e, "enhancement_level"), Text(e, "quality_label"));
    }

    private static PlayerCompareVm MapCompare(IReadOnlyList<string> ids, PlayersBatchDto batch)
    {
        var byId = new Dictionary<string, PlayerDto>(StringComparer.Ordinal);
        foreach (var p in batch.Players ?? [])
        {
            var id = (p.Player?.GovernorId ?? p.GovernorId)?.ToString(CultureInfo.InvariantCulture);
            if (id is not null && p.Player is not null)
                byId.TryAdd(id, p);
        }

        var rows = ids.Where(byId.ContainsKey)
            .Select(id =>
            {
                var dto = byId[id];
                var p = dto.Player!;
                return new PlayerCompareRowVm(
                    id,
                    p.NickName,
                    p.Kid,
                    string.IsNullOrWhiteSpace(p.Alliance?.Abbr) ? null : p.Alliance.Abbr.Trim(),
                    p.Alliance?.Name,
                    p.Power,
                    p.Kills,
                    p.TownCenterLevel,
                    dto.Ranks?.PowerRank,
                    dto.Ranks?.KillsRank
                );
            })
            .ToList();

        var pending = Ids(batch.Pending);
        var failed = Ids(batch.Failed).Except(pending).ToList();
        var notFound = ids.Where(id => !byId.ContainsKey(id) && !pending.Contains(id) && !failed.Contains(id)).ToList();

        return new PlayerCompareVm(
            rows,
            notFound,
            pending.Where(ids.Contains).ToList(),
            failed.Where(ids.Contains).ToList(),
            Sum(rows.Select(r => r.Power)),
            Sum(rows.Select(r => r.Kills))
        );
    }

    private static long? Sum(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (var v in values)
        {
            if (v is { } x)
                total = (total ?? 0) + x;
        }

        return total;
    }

    /// <summary>not_found / pending / failed entries are bare ids (number or string) or objects carrying one.</summary>
    private static List<string> Ids(IReadOnlyList<JsonElement>? entries)
    {
        var list = new List<string>();
        foreach (var e in entries ?? [])
        {
            var id = e.ValueKind switch
            {
                JsonValueKind.Number => e.GetRawText(),
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Object => Text(e, "governor_id") ?? Text(e, "id"),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(id) && !list.Contains(id))
                list.Add(id.Trim());
        }

        return list;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            }
            : null;

    private static int? Int(JsonElement e, string name) =>
        int.TryParse(Text(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
}
