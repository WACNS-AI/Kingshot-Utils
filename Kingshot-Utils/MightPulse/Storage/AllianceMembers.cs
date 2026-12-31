using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Stores a members_full answer (<see cref="AllianceMembersResource"/>) the way pages read it: the alliance's roster copy
/// (<c>alliance:{kid}:{tag}</c>, in the light roster shape) and one full copy per member (<c>player:governor:{id}</c>).
/// One call for the whole alliance; MightPulse bills it one request per member and the rest of the account's minute.
/// </summary>
public static class AllianceMembers
{
    /// <returns>The governor ids of the members stored.</returns>
    public static async Task<IReadOnlyList<string>> SaveAsync(
        StoredResourceStore store,
        AllianceResource alliance,
        AllianceMembersDto dto,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var members = dto.Members ?? [];
        var roster = new AllianceDto
        {
            Ok = dto.Ok,
            Fresh = dto.Fresh,
            CachedAt = dto.CachedAt,
            AgeSeconds = dto.AgeSeconds,
            Refresh = dto.Refresh,
            Aid = dto.Aid,
            Kid = dto.Kid,
            Tag = dto.Tag,
            Include = ["info", "roster"],
            Info = dto.Info,
            Members = members.Select(ToRoster).ToList(),
            MemberCount = dto.MemberCount ?? members.Count,
        };
        await store
            .SaveAsync(
                new StoredCopy(
                    alliance.Key,
                    JsonSerializer.Serialize(roster, MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    now,
                    Math.Max(0, dto.AgeSeconds ?? 0),
                    null,
                    null
                ),
                ct
            )
            .ConfigureAwait(false);

        var saved = new List<string>(members.Count);
        foreach (var m in members)
        {
            if ((m.GovernorId ?? m.Player?.GovernorId) is not { } gid)
                continue;
            var id = gid.ToString(CultureInfo.InvariantCulture);
            await store
                .SaveAsync(
                    new StoredCopy(
                        new PlayerResource(id, PlayerIdType.GovernorId).Key,
                        // As a plain player answer: the same copy a player call stores (without the alliance rank).
                        JsonSerializer.Serialize<PlayerDto>(m, MightPulseJson.Options),
                        MightPulseStatus.Ok,
                        now,
                        Math.Max(0, m.AgeSeconds ?? 0),
                        null,
                        null
                    ),
                    ct
                )
                .ConfigureAwait(false);
            saved.Add(id);
        }

        return saved;
    }

    public static RosterMemberDto ToRoster(AllianceFullMemberDto m) =>
        new()
        {
            Uid = m.Uid ?? m.Player?.Uid,
            GovernorId = m.GovernorId ?? m.Player?.GovernorId,
            Fid = m.Player?.Fid,
            NickName = m.Player?.NickName,
            Power = m.Player?.Power,
            TownCenterLevel = m.Player?.TownCenterLevel,
            Kills = m.Player?.Kills,
            AllianceRank = m.AllianceRank ?? m.Player?.Alliance?.Rank,
            AllianceRankLabel = m.AllianceRankLabel ?? m.Player?.Alliance?.RankLabel,
            Kid = m.Player?.Kid,
            AvatarUrl = m.Player?.AvatarUrl,
        };
}
