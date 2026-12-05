using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.AllianceAccents;

/// <summary>The owner-chosen hue per alliance (<c>alliance_accent</c>, keyed like the search index: kingdom and case-sensitive tag).</summary>
public sealed class AllianceAccentStore(IMySqlDb db)
{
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
    }

    /// <summary>
    /// The hue of the alliance a signed-in member belongs to: the alliance of the governor they hold through an approved claim
    /// (as the search index last saw it). Null for a visitor who is signed out, has no approved claim, or whose alliance has no
    /// colour.
    /// </summary>
    public Task<int?> GetHueForMemberAsync(long? userId, CancellationToken ct) =>
        userId is not { } id
            ? Task.FromResult<int?>(null)
            : db.QuerySingleOrDefaultAsync<int?>(
                """
                SELECT a.hue
                FROM governor_claims c
                JOIN governor_links l ON l.governor_id = c.governor_id AND l.user_id = c.claimant_user_id
                JOIN search_players p ON p.governor_id = c.governor_id
                JOIN alliance_accent a ON a.kingdom_id = p.kid AND a.tag = p.alliance_tag COLLATE utf8mb4_bin
                WHERE c.claimant_user_id = @id AND c.status = 'approved'
                ORDER BY c.decided_utc DESC
                LIMIT 1
                """,
                new { id },
                readOnly: true,
                ct: ct
            );
}
