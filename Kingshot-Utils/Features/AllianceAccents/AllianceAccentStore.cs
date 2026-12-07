using Kingshot_Utils.Data;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.AllianceAccents;

/// <summary>The owner-chosen hue per alliance (<c>alliance_accent</c>, keyed like the search index: kingdom and case-sensitive tag).</summary>
public sealed class AllianceAccentStore(IMySqlDb db, IMemoryCache cache, SafeSiteSettings settings)
{
    // Bumped on every change, so members cached under the old number are looked up again. Per process, like the cache.
    private int _version;

    /// <summary>The widest tag the search index holds.</summary>
    public const int MaxTagLength = 20;

    public Task<int?> GetHueAsync(int kid, string tag, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<int?>(
            "SELECT hue FROM alliance_accent WHERE kingdom_id = @kid AND tag = @tag",
            new { kid, tag },
            readOnly: true,
            ct: ct
        );

    /// <summary>Saves the hue, or clears it when <paramref name="hue"/> is null. A hue outside 0-359 is refused.</summary>
    public async Task SetAsync(int kid, string tag, int? hue, CancellationToken ct)
    {
        if (hue is { } h && !AccentColour.IsHue(h))
            throw new ArgumentOutOfRangeException(nameof(hue), hue, "A hue is 0 to 359.");
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        if (tag.Length > MaxTagLength)
            throw new ArgumentOutOfRangeException(nameof(tag), "An alliance tag is at most " + MaxTagLength + " characters.");

        if (hue is null)
            await db.ExecuteAsync("DELETE FROM alliance_accent WHERE kingdom_id = @kid AND tag = @tag", new { kid, tag }, ct);
        else
            await db.ExecuteAsync(
                """
                INSERT INTO alliance_accent (kingdom_id, tag, hue, updated_utc) VALUES (@kid, @tag, @hue, UTC_TIMESTAMP())
                ON DUPLICATE KEY UPDATE hue = VALUES(hue), updated_utc = VALUES(updated_utc)
                """,
                new { kid, tag, hue },
                ct
            );
        Interlocked.Increment(ref _version);
    }

    /// <summary>How many alliances have a colour.</summary>
    public async Task<long> CountAsync(CancellationToken ct) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM alliance_accent", ct: ct);

    /// <summary>One page of the coloured alliances, newest change first. <paramref name="request"/> must already be clamped to <see cref="CountAsync"/>.</summary>
    public async Task<IReadOnlyList<AllianceAccentRow>> ListAsync(PageRequest request, CancellationToken ct) =>
        await db.QueryAsync<AllianceAccentRow>(
            "SELECT kingdom_id AS Kingdom, tag AS Tag, hue AS Hue, updated_utc AS UpdatedUtc FROM alliance_accent ORDER BY updated_utc DESC, kingdom_id, tag LIMIT @take OFFSET @skip",
            new { take = request.Size, skip = request.Offset },
            readOnly: true,
            ct: ct
        );

    /// <summary>Whether the search index knows this alliance (the owner can only colour alliances that exist).</summary>
    public async Task<bool> AllianceExistsAsync(int kid, string tag, CancellationToken ct) =>
        await db.ExecuteScalarAsync<int>(
            "SELECT EXISTS (SELECT 1 FROM search_alliances WHERE kid = @kid AND tag = @tag)",
            new { kid, tag },
            ct
        ) == 1;

    /// <summary>
    /// The hue of the alliance a signed-in member belongs to: the alliance of the governor they hold through an approved claim
    /// (as the search index last saw it). Null for a visitor who is signed out, has no approved claim, or whose alliance has no
    /// colour.
    /// </summary>
    public async Task<int?> GetHueForMemberAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } id)
            return null;
        var key = $"alliance-accent:member:{Volatile.Read(ref _version)}:{id}";
        if (cache.TryGetValue(key, out int? cached))
            return cached;

        var hue = await QueryMemberHueAsync(id, ct);
        var seconds = (await settings.GetAsync(ct)).MoodCacheSeconds;
        cache.Set(key, hue, TimeSpan.FromSeconds(seconds));
        return hue;
    }

    /// <summary>
    /// The uncached lookup. governor_claims.governor_id is text and search_players.governor_id a number: the number is derived
    /// from the claim row (already narrowed to one member by claimant_user_id), so search_players is read by its primary key.
    /// </summary>
    internal Task<int?> QueryMemberHueAsync(long id, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<int?>(
            MemberHueSql,
            new { id },
            readOnly: true,
            ct: ct
        );

    internal const string MemberHueSql = """
        SELECT a.hue
        FROM governor_claims c
        JOIN governor_links l ON l.governor_id = c.governor_id AND l.user_id = c.claimant_user_id
        JOIN search_players p ON p.governor_id = CAST(c.governor_id AS UNSIGNED)
        JOIN alliance_accent a ON a.kingdom_id = p.kid AND a.tag = p.alliance_tag COLLATE utf8mb4_bin
        WHERE c.claimant_user_id = @id AND c.status = 'approved'
        ORDER BY c.decided_utc DESC
        LIMIT 1
        """;
}

/// <summary>One coloured alliance of the owner's list.</summary>
public sealed record AllianceAccentRow(int Kingdom, string Tag, short Hue, DateTime UpdatedUtc);
