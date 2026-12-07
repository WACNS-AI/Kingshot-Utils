namespace Kingshot_Utils.Features.Intel.Troops;

/// <summary>One chip of the troop badge row: the type (resource <c>Troop.&lt;type&gt;</c>), its tier and Truegold level (either may be unknown).</summary>
public sealed record TroopBadgeVm(string Type, int? Tier, int? Truegold);

/// <summary>Model of <c>Intel/_TroopBadges</c>: the chips in <see cref="TroopTypes.All"/> order, and the "data as of" time. No chips means "Troop tiers not available yet" (never zero).</summary>
public sealed record TroopBadgesVm(IReadOnlyList<TroopBadgeVm> Badges, DateTime? DataUtc)
{
    /// <summary>The chips of a stored row: a type with neither tier nor Truegold level is left out. Null (nothing stored) gives an empty row.</summary>
    public static TroopBadgesVm From(StoredTroops? stored) =>
        stored is null
            ? new TroopBadgesVm([], null)
            : new TroopBadgesVm(
                TroopTypes
                    .All.Select(type => (type, v: stored.Troops.Of(type)))
                    .Where(x => x.v.Tier is not null || x.v.Truegold is not null)
                    .Select(x => new TroopBadgeVm(x.type, x.v.Tier, x.v.Truegold))
                    .ToList(),
                stored.DataUtc
            );
}
