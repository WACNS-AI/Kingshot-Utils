using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The snoozes of the "Needs you" queue (<c>admin_queue_snoozes</c>, one row per item key).</summary>
public sealed class AdminQueueSnoozeStore(IMySqlDb db, TimeProvider time)
{
    public const int MaxKey = 80;
    public const int MaxBy = 60;

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private sealed class Row
    {
        public string ItemKey { get; set; } = "";
        public DateTime UntilUtc { get; set; }
        public int CountAtSnooze { get; set; }
        public string? SnoozedBy { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    /// <summary>The snoozes that have not run out yet.</summary>
    public async Task<IReadOnlyList<QueueSnooze>> ActiveAsync(CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                "SELECT item_key AS ItemKey, until_utc AS UntilUtc, count_at_snooze AS CountAtSnooze, snoozed_by AS SnoozedBy, created_utc AS CreatedUtc "
                    + "FROM admin_queue_snoozes WHERE until_utc > @now",
                new { now = time.GetUtcNow().UtcDateTime },
                ct: ct
            )
        )
            .Select(r => new QueueSnooze(r.ItemKey, Utc(r.UntilUtc), r.CountAtSnooze, r.SnoozedBy, Utc(r.CreatedUtc)))
            .ToList();

    /// <summary>Saves (or replaces) the snooze of one item, and deletes the ones that ran out more than a day ago.</summary>
    public async Task SaveAsync(string itemKey, DateTime untilUtc, int countAtSnooze, string? by, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await db.ExecuteAsync(
            "INSERT INTO admin_queue_snoozes (item_key, until_utc, count_at_snooze, snoozed_by, created_utc) VALUES (@itemKey, @untilUtc, @count, @by, @now) "
                + "ON DUPLICATE KEY UPDATE until_utc = VALUES(until_utc), count_at_snooze = VALUES(count_at_snooze), snoozed_by = VALUES(snoozed_by), created_utc = VALUES(created_utc)",
            new
            {
                itemKey,
                untilUtc,
                count = countAtSnooze,
                by = by is { Length: > MaxBy } ? by[..MaxBy] : by,
                now,
            },
            ct
        );
        await db.ExecuteAsync("DELETE FROM admin_queue_snoozes WHERE until_utc < @cutoff", new { cutoff = now.AddDays(-1) }, ct);
    }
}
