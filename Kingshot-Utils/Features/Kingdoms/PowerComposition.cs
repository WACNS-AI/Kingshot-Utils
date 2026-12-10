using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// The composition bar of kingdom power (spec S4 D10): each part's share is of the parts' own sum, because the API does not say the
/// parts add up to the kingdom total. A part the API did not send is left out and named, never shown as zero.
/// </summary>
public static class PowerComposition
{
    /// <param name="Parts">The parts with a value, in the configured order.</param>
    /// <param name="Missing">Configured parts with no value (their setting keys).</param>
    /// <param name="Total">The sum of the parts with a value.</param>
    public sealed record Result(IReadOnlyList<CompositionPartVm> Parts, IReadOnlyList<string> Missing, long Total);

    /// <summary>Builds the bar for the configured part keys. Unknown keys count as missing; a repeated key is read once.</summary>
    public static Result Build(KingdomDto k, IReadOnlyList<string> keys)
    {
        var present = new List<(string Key, long Value)>();
        var missing = new List<string>();
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            if (ValueOf(k, key) is { } value && value >= 0)
                present.Add((key, value));
            else
                missing.Add(key);
        }

        var total = present.Sum(p => p.Value);
        var parts = total <= 0
            ? (IReadOnlyList<CompositionPartVm>)[]
            : present.Select(p => new CompositionPartVm(p.Key, p.Value, p.Value / (double)total)).ToList();
        return new Result(parts, missing, total);
    }

    /// <summary>The value of one part key (hero, troop, building, research, pet, master), or null when the API did not send it.</summary>
    public static long? ValueOf(KingdomDto k, string key) =>
        key switch
        {
            "hero" => k.HeroPower,
            "troop" => k.TroopPower,
            "building" => k.BuildingPower,
            "research" => k.ResearchPower,
            "pet" => k.PetPower,
            "master" => k.MasterPower,
            _ => null,
        };
}
