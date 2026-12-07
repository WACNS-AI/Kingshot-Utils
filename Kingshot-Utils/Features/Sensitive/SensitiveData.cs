using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Sensitive;

/// <summary>What the caller may see of the two sensitive kinds: map location, and shield or burn status.</summary>
public sealed record SensitiveGrants(bool Location, bool ShieldBurn)
{
    public static SensitiveGrants None { get; } = new(false, false);

    public static SensitiveGrants All { get; } = new(true, true);
}

public enum ShieldKind
{
    None,
    Shield,
    Burn,
}

/// <summary>
/// A player's shield or burn at the time of the stored copy. <see cref="DataAsOfUtc"/> is when that copy was taken and
/// <see cref="MaxAge"/> is the admin's limit (<c>sensitive.shield_max_age_minutes</c>): past it the page must say "may have changed".
/// </summary>
public sealed record ShieldState(ShieldKind Kind, DateTimeOffset? EndsUtc, DateTimeOffset? DataAsOfUtc = null, TimeSpan MaxAge = default)
{
    /// <summary>True when the copy is known and no older than the limit. An unknown copy time is never fresh.</summary>
    public bool IsFresh(DateTimeOffset now) => DataAsOfUtc is { } asOf && MaxAge > TimeSpan.Zero && now - asOf <= MaxAge;

    /// <summary>The state is active now (it has an end in the future).</summary>
    public bool IsActive(DateTimeOffset now) => Kind != ShieldKind.None && EndsUtc is { } e && e > now;
}

/// <summary>
/// The one place that decides who sees map location and shield or burn status (spec S1 section 6.7). Builders call
/// <see cref="GrantsAsync"/> once, then <see cref="Redact(PlayerBaseDto, SensitiveGrants)"/> before any view exists.
/// Surfaces with no user context (share cards, feeds, push, Discord, bot, public API, recaps) never take this type: they use <see cref="PublicPlayer"/>.
/// </summary>
public interface ISensitiveData
{
    /// <summary>One grant per kind for the current visitor. <paramref name="shieldBurnKey"/> is the surface's key: <c>player.shield-burn</c>, <c>alliance.shield-burn</c> or <c>kvk.shield-status</c>. Location always uses <c>player.location</c>.</summary>
    Task<SensitiveGrants> GrantsAsync(string shieldBurnKey, CancellationToken ct = default);

    /// <summary>The same for a given Me context, for jobs and tests that have no request.</summary>
    Task<SensitiveGrants> GrantsForAsync(string shieldBurnKey, MeContext me, CancellationToken ct = default);

    /// <summary>The player with X, Y and/or the shield and burn times set to null where not granted.</summary>
    PlayerBaseDto Redact(PlayerBaseDto p, SensitiveGrants g);

    /// <summary>The whole envelope with its player redacted.</summary>
    PlayerDto Redact(PlayerDto dto, SensitiveGrants g);

    /// <summary>Null when shield or burn is not granted. Otherwise the state read from the end times (never null then: <see cref="ShieldKind.None"/> when nothing active).</summary>
    ShieldState? ShieldOf(PlayerBaseDto p, SensitiveGrants g, DateTimeOffset now, DateTimeOffset? dataAsOfUtc = null);
}

public sealed class SensitiveData(IAccessService? access = null, ISiteSettingsService? settings = null) : ISensitiveData
{
    public const string LocationKey = "player.location";

    /// <summary>The keys a surface may pass to <see cref="GrantsAsync"/>.</summary>
    public static bool IsShieldBurnKey(string key) => FeatureCatalog.Find(key)?.Sensitivity == FeatureSensitivity.ShieldBurn;

    public async Task<SensitiveGrants> GrantsAsync(string shieldBurnKey, CancellationToken ct = default)
    {
        Check(shieldBurnKey);
        if (access is null)
            return SensitiveGrants.None;
        if (settings is not null)
            await settings.GetAsync(ct); // warms the snapshot ShieldOf reads without waiting
        return new SensitiveGrants(await access.CanAsync(LocationKey, ct), await access.CanAsync(shieldBurnKey, ct));
    }

    public async Task<SensitiveGrants> GrantsForAsync(string shieldBurnKey, MeContext me, CancellationToken ct = default)
    {
        Check(shieldBurnKey);
        if (access is null)
            return SensitiveGrants.None;
        if (settings is not null)
            await settings.GetAsync(ct);
        return new SensitiveGrants(
            await access.GateForAsync(LocationKey, me, ct) is FeatureGate.Allowed,
            await access.GateForAsync(shieldBurnKey, me, ct) is FeatureGate.Allowed
        );
    }

    public PlayerBaseDto Redact(PlayerBaseDto p, SensitiveGrants g)
    {
        if (!g.Location)
            p = p with { X = null, Y = null };
        if (!g.ShieldBurn)
            p = p with { ShieldEndtime = null, BurnEndtime = null };
        return p;
    }

    public PlayerDto Redact(PlayerDto dto, SensitiveGrants g) => dto.Player is { } p ? dto with { Player = Redact(p, g) } : dto;

    public ShieldState? ShieldOf(PlayerBaseDto p, SensitiveGrants g, DateTimeOffset now, DateTimeOffset? dataAsOfUtc = null)
    {
        if (!g.ShieldBurn)
            return null;

        var s = settings?.Peek() ?? new SiteSettings();
        var maxFuture = Math.Clamp(s.SensitiveMaxFutureDays, SiteSettings.MinSensitiveMaxFutureDays, SiteSettings.MaxSensitiveMaxFutureDays);
        var maxAge = TimeSpan.FromMinutes(Math.Clamp(s.SensitiveShieldMaxAgeMinutes, SiteSettings.MinSensitiveShieldMaxAgeMinutes, SiteSettings.MaxSensitiveShieldMaxAgeMinutes));
        var shield = ShieldTimes.EndOf(p.ShieldEndtime, now, maxFuture);
        var burn = ShieldTimes.EndOf(p.BurnEndtime, now, maxFuture);

        // A shield stops attacks, so when both look active the shield is the one that matters.
        if (shield is { } se)
            return new ShieldState(ShieldKind.Shield, se, dataAsOfUtc, maxAge);
        if (burn is { } be)
            return new ShieldState(ShieldKind.Burn, be, dataAsOfUtc, maxAge);
        return new ShieldState(ShieldKind.None, null, dataAsOfUtc, maxAge);
    }

    private static void Check(string key)
    {
        if (!IsShieldBurnKey(key))
            throw new ArgumentException($"'{key}' is not a shield or burn feature key.", nameof(key));
    }
}

/// <summary>Reads the API's shield and burn end times (spec S1 section 6.7 rule 4).</summary>
public static class ShieldTimes
{
    /// <summary>A value above this is milliseconds, else seconds. Seconds stay below it until the year 5138.</summary>
    public const long MillisecondsThreshold = 100_000_000_000;

    /// <summary>
    /// The end instant, or null for: no value, zero or negative, already past, further than <paramref name="maxFutureDays"/> ahead
    /// (bad data), or too large to be a date. Garbage is ignored and never shown as active.
    /// </summary>
    public static DateTimeOffset? EndOf(long? raw, DateTimeOffset now, int maxFutureDays)
    {
        if (raw is not { } v || v <= 0)
            return null;

        DateTimeOffset end;
        try
        {
            end = v > MillisecondsThreshold ? DateTimeOffset.FromUnixTimeMilliseconds(v) : DateTimeOffset.FromUnixTimeSeconds(v);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        return end <= now || end > now.AddDays(maxFutureDays) ? null : end;
    }
}

/// <summary>
/// The only way a surface without a user context (share card, calendar feed, push, Discord, bot, public API, recap) takes a player:
/// the sensitive fields are always dropped. Those builders never receive <see cref="ISensitiveData"/> (a test enforces it).
/// </summary>
public static class PublicPlayer
{
    public static PlayerBaseDto From(PlayerBaseDto p) => p with { X = null, Y = null, ShieldEndtime = null, BurnEndtime = null };

    public static PlayerDto From(PlayerDto dto) => dto.Player is { } p ? dto with { Player = From(p) } : dto;
}
