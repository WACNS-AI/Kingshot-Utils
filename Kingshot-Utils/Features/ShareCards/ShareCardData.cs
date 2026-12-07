using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// Everything a card draws. Nothing else reaches the image, and the cache key hashes exactly these fields.
/// <see cref="EntityId"/> is the entity's canonical identity from its stored row (governor id; kid/tag as stored), never the
/// request's spelling, so every spelling of one entity shares one cache file and one drawing.
/// </summary>
public sealed record ShareCardFields(string Kind, string EntityId, string Title, string? Tag, int? Kid, string HeadlineLabel, string HeadlineValue, string SiteName = "");

/// <summary>Where cards get their data: the stored copies and the search index only, never a live MightPulse call.</summary>
public interface IShareCardSource
{
    /// <summary>Null when the player is unknown or on the removal list.</summary>
    Task<ShareCardFields?> PlayerAsync(string governorId, CancellationToken ct);

    Task<ShareCardFields?> AllianceAsync(int kid, string tag, CancellationToken ct);
}

[ListsPlayers(PrivacySurface.ShareCard)]
public sealed class SearchShareCardSource(IMySqlDb db, Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy) : IShareCardSource
{
    private sealed class PlayerRow
    {
        public long GovernorId { get; set; }
        public long? Uid { get; set; }
        public string NickName { get; set; } = "";
        public int? Kid { get; set; }
        public string? AllianceTag { get; set; }
        public long? Power { get; set; }
    }

    private sealed class AllianceRow
    {
        public string? Name { get; set; }
        public string Tag { get; set; } = "";
        public long? Power { get; set; }
        public int? MemberCount { get; set; }
    }

    public async Task<ShareCardFields?> PlayerAsync(string governorId, CancellationToken ct)
    {
        if (!long.TryParse(governorId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            return null;
        var row = await db.QuerySingleOrDefaultAsync<PlayerRow>(
            "SELECT governor_id AS GovernorId, uid AS Uid, nick_name AS NickName, kid AS Kid, alliance_tag AS AllianceTag, power AS Power FROM search_players WHERE governor_id = @id",
            new { id },
            readOnly: true,
            ct: ct
        );
        if (row is null || await privacy.IsOptedOutAsync(row.GovernorId, row.Uid, ct))
            return null;
        return new ShareCardFields("player", row.GovernorId.ToString(System.Globalization.CultureInfo.InvariantCulture), row.NickName, row.AllianceTag, row.Kid, "Power", ShareCardRenderer.Compact(row.Power));
    }

    public async Task<ShareCardFields?> AllianceAsync(int kid, string tag, CancellationToken ct)
    {
        var row = await db.QuerySingleOrDefaultAsync<AllianceRow>(
            "SELECT name AS Name, tag AS Tag, power AS Power, member_count AS MemberCount FROM search_alliances WHERE kid = @kid AND tag = @tag COLLATE utf8mb4_0900_ai_ci",
            new { kid, tag },
            readOnly: true,
            ct: ct
        );
        if (row is null)
            return null;
        return new ShareCardFields("alliance", kid.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + row.Tag, string.IsNullOrWhiteSpace(row.Name) ? row.Tag : row.Name!, row.Tag, kid, "Power", ShareCardRenderer.Compact(row.Power));
    }
}
