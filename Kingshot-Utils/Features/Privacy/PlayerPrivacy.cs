using System.Globalization;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>Every place the site lists, shows or sends a player. Each has one behaviour for an opted-out player (<see cref="PrivacyModes"/>).</summary>
public enum PrivacySurface
{
    Search,
    Suggest,
    Board,
    Roster,
    Profile,
    ShareCard,
    Compare,
    Target,
    Signup,
    Code,
    Recap,
    Notification,
    Bot,
    Export,
    Feed,
}

/// <summary>The governor ID and/or uid a row is about. Either may be null; both are matched against the removal list.</summary>
public readonly record struct PlayerRef(string? GovernorId, string? Uid)
{
    public static PlayerRef OfGovernor(string? governorId) => new(governorId, null);

    public static PlayerRef OfGovernor(long governorId) => new(governorId.ToString(CultureInfo.InvariantCulture), null);
}

public static class PrivacyModes
{
    public const string Drop = "drop", Mask = "mask";

    /// <summary>Surfaces whose behaviour the owner may change; every other surface always drops.</summary>
    public static bool IsEditable(PrivacySurface surface) => surface is PrivacySurface.Board or PrivacySurface.Roster;

    public static string Of(SiteSettings settings, PrivacySurface surface) =>
        surface switch
        {
            PrivacySurface.Board => Normalize(settings.PrivacySurfaceBoard),
            PrivacySurface.Roster => Normalize(settings.PrivacySurfaceRoster),
            _ => Drop,
        };

    /// <summary>Anything but "drop" in a stored value is "mask" (the default for the two editable surfaces).</summary>
    public static string Normalize(string? mode) => string.Equals(mode, Drop, StringComparison.OrdinalIgnoreCase) ? Drop : Mask;
}

/// <summary>Marks a class that returns, renders, sends or saves lists of players. Such a class must take <see cref="IPlayerPrivacy"/> (checked by <c>PrivacyCoverageTests</c>).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ListsPlayersAttribute(PrivacySurface surface) : Attribute
{
    public PrivacySurface Surface { get; } = surface;
}

/// <summary>
/// The one question every listing asks: may this player be shown? It sits on top of <see cref="PlayerRemovals"/> (the store
/// that deletes data and never saves it again) and adds the per-surface behaviour. Surfaces with no user context drop.
/// </summary>
public interface IPlayerPrivacy
{
    /// <summary>True when the governor ID or the uid is on the removal list. A reference with neither is never opted out.</summary>
    ValueTask<bool> IsOptedOutAsync(PlayerRef who, CancellationToken ct = default);

    /// <summary>The governor IDs on the list (canonical form, no leading zeros); each node trusts its copy for 60 s.</summary>
    ValueTask<IReadOnlySet<string>> OptedOutGovernorIdsAsync(CancellationToken ct = default);

    /// <summary>
    /// The rows without opted-out players when the surface drops. When the surface masks, every row is returned and the caller
    /// shows "Hidden player" (<see cref="MaskedAsync"/> or the ID set says which rows) with no link, keeping rank and totals.
    /// </summary>
    ValueTask<IReadOnlyList<T>> FilterAsync<T>(IEnumerable<T> rows, Func<T, PlayerRef> who, PrivacySurface surface, CancellationToken ct = default);

    /// <summary>True when the player is opted out and the surface masks them (shows "Hidden player") instead of dropping them.</summary>
    ValueTask<bool> MaskedAsync(PlayerRef who, PrivacySurface surface, CancellationToken ct = default);

    /// <summary>The surface's behaviour right now: <see cref="PrivacyModes.Drop"/> or <see cref="PrivacyModes.Mask"/>.</summary>
    ValueTask<string> ModeAsync(PrivacySurface surface, CancellationToken ct = default);
}

public sealed class PlayerPrivacy(PlayerRemovals removals, ISiteSettingsService? settings = null) : IPlayerPrivacy
{
    public ValueTask<bool> IsOptedOutAsync(PlayerRef who, CancellationToken ct = default) =>
        new(removals.IsRemovedAsync(who.GovernorId, who.Uid, ct));

    public async ValueTask<IReadOnlySet<string>> OptedOutGovernorIdsAsync(CancellationToken ct = default) =>
        await removals.RemovedGovernorIdsAsync(ct);

    public async ValueTask<IReadOnlyList<T>> FilterAsync<T>(
        IEnumerable<T> rows,
        Func<T, PlayerRef> who,
        PrivacySurface surface,
        CancellationToken ct = default
    )
    {
        var list = rows as IReadOnlyList<T> ?? rows.ToList();
        if (await ModeAsync(surface, ct) == PrivacyModes.Mask || list.Count == 0)
            return list;
        var kept = new List<T>(list.Count);
        foreach (var row in list)
            if (!await IsOptedOutAsync(who(row), ct))
                kept.Add(row);
        return kept;
    }

    public async ValueTask<bool> MaskedAsync(PlayerRef who, PrivacySurface surface, CancellationToken ct = default) =>
        await ModeAsync(surface, ct) == PrivacyModes.Mask && await IsOptedOutAsync(who, ct);

    public async ValueTask<string> ModeAsync(PrivacySurface surface, CancellationToken ct = default) =>
        PrivacyModes.IsEditable(surface) && settings is not null
            ? PrivacyModes.Of(await settings.GetAsync(ct), surface)
            : PrivacyModes.IsEditable(surface)
                ? PrivacyModes.Of(new SiteSettings(), surface)
                : PrivacyModes.Drop;
}

public static class PlayerPrivacyExtensions
{
    /// <summary>The check for a governor ID and uid held as text.</summary>
    public static ValueTask<bool> IsOptedOutAsync(this IPlayerPrivacy privacy, string? governorId, string? uid, CancellationToken ct = default) =>
        privacy.IsOptedOutAsync(new PlayerRef(governorId, uid), ct);

    /// <summary>The check for numeric IDs (search rows, MightPulse DTOs).</summary>
    public static ValueTask<bool> IsOptedOutAsync(this IPlayerPrivacy privacy, long? governorId, long? uid, CancellationToken ct = default) =>
        privacy.IsOptedOutAsync(
            new PlayerRef(governorId?.ToString(CultureInfo.InvariantCulture), uid?.ToString(CultureInfo.InvariantCulture)),
            ct
        );
}
