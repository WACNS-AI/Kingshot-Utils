using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Home;

/// <summary>The marker behind "since your last visit" (S9 section 6.6).</summary>
public interface IHomeVisits
{
    /// <summary>Records this Home view and returns the time of the previous visit's last view (null on a first visit).</summary>
    Task<DateTimeOffset?> TouchAsync(long userId, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>
/// <c>user_home_visit</c>: one upsert, then one read. A view more than <c>home.visit.gap_minutes</c> after the last one starts a new visit and moves the
/// marker; views inside one visit (reloads, the KvK auto-reload, coming back from a card) keep it, so the divider stays where it was. <c>GREATEST</c> keeps an out-of-order view from moving the marker back. MySQL applies the
/// <c>UPDATE</c> assignments left to right, so <c>previous_utc</c> reads the old <c>last_utc</c>.
/// </summary>
public sealed class HomeVisits(IMySqlDb db, ISettings settings) : IHomeVisits
{
    public const string UpsertSql = """
        INSERT INTO user_home_visit (user_id, last_utc, previous_utc) VALUES (@userId, @now, NULL)
        ON DUPLICATE KEY UPDATE
            previous_utc = IF(@now >= last_utc + INTERVAL @gap MINUTE, last_utc, previous_utc),
            last_utc     = GREATEST(last_utc, @now)
        """;

    public async Task<DateTimeOffset?> TouchAsync(long userId, DateTimeOffset now, CancellationToken ct = default)
    {
        var gap = await settings.GetAsync(HomeSettings.VisitGapMinutes, ct);
        await db.ExecuteAsync(UpsertSql, new { userId, now = now.UtcDateTime, gap }, ct);
        var previous = await db.ExecuteScalarAsync<DateTime?>("SELECT previous_utc FROM user_home_visit WHERE user_id = @userId", new { userId }, ct);
        return previous is { } p ? new DateTimeOffset(DateTime.SpecifyKind(p, DateTimeKind.Utc)) : null;
    }
}
