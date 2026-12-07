using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>When a signed-in user last looked at "Claimed for you" (table <c>gift_receipt_seen</c>). Receipts newer than this carry a "New" badge.</summary>
public sealed class GiftReceiptSeenStore(IMySqlDb db, TimeProvider time)
{
    public async Task<DateTime?> GetAsync(long userId, CancellationToken ct = default)
    {
        var seen = await db.ExecuteScalarAsync<DateTime?>("SELECT seen_utc FROM gift_receipt_seen WHERE user_id = @userId", new { userId }, ct).ConfigureAwait(false);
        return seen is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
    }

    /// <summary>Marks everything up to now as seen. The mark only moves forward.</summary>
    public Task MarkSeenAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO gift_receipt_seen (user_id, seen_utc) VALUES (@userId, @now) AS new
            ON DUPLICATE KEY UPDATE seen_utc = GREATEST(gift_receipt_seen.seen_utc, new.seen_utc)
            """,
            new { userId, now = time.GetUtcNow().UtcDateTime },
            ct
        );
}
