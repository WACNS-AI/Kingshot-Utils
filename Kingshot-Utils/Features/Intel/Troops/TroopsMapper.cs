using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Features.Intel.Troops;

/// <summary>The troop types the <c>player_troops</c> table has columns for (the Q1 game's three). Order is the badge order.</summary>
public static class TroopTypes
{
    public static readonly IReadOnlyList<string> All = ["infantry", "cavalry", "archer"];
}

/// <summary>One troop type of a player: its tier (1 up) and Truegold level. Either may be unknown (null), never zero-for-unknown.</summary>
public readonly record struct TroopType(int? Tier, int? Truegold);

/// <summary>The latest tier and Truegold level per troop type of one player, and the best tier across types.</summary>
public sealed record PlayerTroops(TroopType Infantry, TroopType Cavalry, TroopType Archer)
{
    public TroopType Of(string type) =>
        type switch
        {
            "infantry" => Infantry,
            "cavalry" => Cavalry,
            "archer" => Archer,
            _ => default,
        };

    public int? BestTier => new[] { Infantry.Tier, Cavalry.Tier, Archer.Tier }.Max();

    public bool HasData =>
        BestTier is not null || Infantry.Truegold is not null || Cavalry.Truegold is not null || Archer.Truegold is not null;
}

/// <summary>
/// Reads the raw <c>troops</c> block defensively. The API docs show the first form below; no real answer is recorded in the repo yet, so this reads by
/// name, accepting the plausible forms, and skips anything it cannot read (a missing or unreadable block gives <c>null</c>, never zeros):
/// <list type="bullet">
/// <item>an object keyed by type (<c>{"infantry": {...}, "cavalry": {...}}</c>), possibly wrapped under <c>troops</c>, <c>tiers</c>, <c>types</c>, <c>by_type</c> or <c>data</c>;</item>
/// <item>an array of objects naming their type (<c>type</c>, <c>name</c>, <c>key</c> or <c>troop</c>);</item>
/// <item>a type's value as a number (the tier), a text such as "T11", or an object with the tier under <c>tier</c>/<c>level</c>/<c>troop_tier</c>/<c>max_tier</c>/<c>highest_tier</c>
/// and the Truegold level under <c>truegold_level</c>/<c>tg_level</c>, else <c>truegold</c>/<c>tg</c> (in the docs <c>truegold</c> only says yes or no).</item>
/// </list>
/// Counts are never read. Before <c>api.include_troops</c> is switched on, a real response must be saved as a fixture.
/// </summary>
public static class TroopsMapper
{
    private static readonly string[] Wrappers = ["troops", "tiers", "types", "by_type", "data"];
    private static readonly string[] TierNames = ["tier", "troop_tier", "max_tier", "highest_tier", "level"];
    private static readonly string[] TruegoldLevelNames = ["truegold_level", "tg_level"];
    private static readonly string[] TruegoldNames = ["truegold", "tg", "true_gold"];
    private static readonly string[] TypeNames = ["type", "name", "key", "troop", "troop_type"];

    /// <summary>The tiers read from a block, or null when it carries none (absent, hidden, unreadable).</summary>
    public static PlayerTroops? Map(TroopsDto? dto)
    {
        if (dto is null)
            return null;
        try
        {
            var root = Unwrap(dto.Raw, 0);
            if (root.ValueKind == JsonValueKind.Object && Find(root, "hidden") is { ValueKind: JsonValueKind.True })
                return null;
            var found = new Dictionary<string, TroopType>(StringComparer.Ordinal);
            foreach (var type in TroopTypes.All)
            {
                if (ValueOf(root, type) is { } v && Read(v) is { } t && (t.Tier is not null || t.Truegold is not null))
                    found[type] = t;
            }

            var result = new PlayerTroops(
                found.GetValueOrDefault("infantry"),
                found.GetValueOrDefault("cavalry"),
                found.GetValueOrDefault("archer")
            );
            return result.HasData ? result : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }

    private static JsonElement Unwrap(JsonElement e, int depth)
    {
        if (depth >= 3 || e.ValueKind != JsonValueKind.Object)
            return e;
        if (TroopTypes.All.Any(t => ValueOf(e, t) is not null))
            return e;
        foreach (var name in Wrappers)
        {
            if (Find(e, name) is { ValueKind: JsonValueKind.Object or JsonValueKind.Array } inner)
                return Unwrap(inner, depth + 1);
        }

        return e;
    }

    private static JsonElement? Find(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var p in obj.EnumerateObject())
        {
            foreach (var n in names)
            {
                if (string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase))
                    return p.Value;
            }
        }

        return null;
    }

    private static JsonElement? ValueOf(JsonElement root, string type)
    {
        // "archer" may arrive as "archers" or "archery".
        string[] names = type == "archer" ? ["archer", "archers", "archery"] : [type, type + "s"];
        if (root.ValueKind == JsonValueKind.Object)
            return Find(root, names);
        if (root.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Find(item, TypeNames) is not { ValueKind: JsonValueKind.String } label)
                continue;
            if (names.Contains(label.GetString()?.Trim(), StringComparer.OrdinalIgnoreCase))
                return item;
        }

        return null;
    }

    private static TroopType? Read(JsonElement v) =>
        v.ValueKind switch
        {
            JsonValueKind.Number or JsonValueKind.String => new TroopType(Tier(v), null),
            JsonValueKind.Object => new TroopType(
                Find(v, TierNames) is { } t ? Tier(t) : null,
                (Find(v, TruegoldLevelNames) ?? Find(v, TruegoldNames)) is { } g ? Level(g) : null
            ),
            _ => null,
        };

    private static int? Tier(JsonElement e) => Level(e) is >= 1 and <= 250 and var n ? n : null;

    private static int? Level(JsonElement e)
    {
        int? n = null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i))
            n = i;
        else if (e.ValueKind == JsonValueKind.String && e.GetString() is { } s)
        {
            s = s.Trim().TrimStart('T', 't', 'G', 'g');
            if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                n = parsed;
        }

        return n is >= 0 and <= 250 ? n : null;
    }
}
