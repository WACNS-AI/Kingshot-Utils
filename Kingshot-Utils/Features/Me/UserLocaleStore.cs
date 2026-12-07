using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.Me;

/// <summary>A signed-in user's saved language (a culture name such as <c>ar</c>) and IANA time zone. Either may be null.</summary>
public sealed record UserLocale(string? Culture, string? TimeZoneId);

/// <summary>
/// <c>user_locale</c>: the language and time zone a signed-in user chose, kept so a new device starts the same way. The cookie stays
/// the source of truth for the request; this row only fills in when there is none. Saving raises <see cref="UserLocaleChanged"/>.
/// </summary>
public sealed partial class UserLocaleStore(IMySqlDb db, IDomainEventPublisher events, TimeProvider time)
{
    public const int MaxTimeZoneLength = 64;
    public const int MaxCultureLength = 10;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_+\-]*(/[A-Za-z0-9_+\-]+){0,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex ZonePattern();

    /// <summary>True for an IANA id this server can resolve (<c>Africa/Cairo</c>, <c>UTC</c>).</summary>
    public static bool IsValidTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && id.Length <= MaxTimeZoneLength
        && ZonePattern().IsMatch(id)
        && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public async Task<UserLocale?> GetAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            "SELECT culture AS Culture, time_zone_id AS TimeZoneId FROM user_locale WHERE user_id = @userId",
            new { userId },
            readOnly: true,
            ct: ct
        );
        return row is null ? null : new UserLocale(row.Culture, row.TimeZoneId);
    }

    /// <summary>Saves the culture (a name the caller has already checked against the enabled cultures). Leaves the time zone alone.</summary>
    public async Task SetCultureAsync(long userId, string culture, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        if (culture.Length > MaxCultureLength)
            throw new ArgumentException("Culture name too long.", nameof(culture));
        await db.ExecuteAsync(
            """
            INSERT INTO user_locale (user_id, culture, updated_utc) VALUES (@userId, @culture, @now)
            ON DUPLICATE KEY UPDATE culture = VALUES(culture), updated_utc = VALUES(updated_utc)
            """,
            new { userId, culture, now = Now },
            ct
        );
        await events.PublishAsync(new UserLocaleChanged(userId, Now), ct);
    }

    /// <summary>
    /// Saves the time zone. With <paramref name="onlyIfEmpty"/> an existing choice is kept (the browser's detection never
    /// overwrites what the user picked). Returns false when the id is not a valid zone or nothing changed.
    /// </summary>
    public async Task<bool> SetTimeZoneAsync(long userId, string timeZoneId, bool onlyIfEmpty, CancellationToken ct = default)
    {
        if (!IsValidTimeZone(timeZoneId))
            return false;
        // One statement, so a manual choice saved a moment earlier can never be overwritten by detection.
        var sql = onlyIfEmpty
            ? """
              INSERT INTO user_locale (user_id, time_zone_id, updated_utc) VALUES (@userId, @timeZoneId, @now)
              ON DUPLICATE KEY UPDATE
                  updated_utc = IF(time_zone_id IS NULL OR time_zone_id = '', VALUES(updated_utc), updated_utc),
                  time_zone_id = IF(time_zone_id IS NULL OR time_zone_id = '', VALUES(time_zone_id), time_zone_id)
              """
            : """
              INSERT INTO user_locale (user_id, time_zone_id, updated_utc) VALUES (@userId, @timeZoneId, @now)
              ON DUPLICATE KEY UPDATE time_zone_id = VALUES(time_zone_id), updated_utc = VALUES(updated_utc)
              """;
        await db.ExecuteAsync(sql, new { userId, timeZoneId, now = Now }, ct);
        if (onlyIfEmpty && (await GetAsync(userId, ct))?.TimeZoneId != timeZoneId)
            return false; // an existing choice was kept
        await events.PublishAsync(new UserLocaleChanged(userId, Now), ct);
        return true;
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public string? Culture { get; set; }
        public string? TimeZoneId { get; set; }
    }
}
