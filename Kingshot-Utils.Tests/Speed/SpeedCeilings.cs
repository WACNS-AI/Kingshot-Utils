using System.Text.Json;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>The most queries and the most milliseconds one page may take, as recorded in ceilings.json.</summary>
internal sealed record Ceiling(int Queries, int Ms);

/// <summary>
/// The per-page ceilings. Kept in one JSON file next to the tests (copied to the output folder), keyed by route template.
/// </summary>
internal static class SpeedCeilings
{
    public const string FileName = "ceilings.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public static IReadOnlyDictionary<string, Ceiling> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Speed", FileName);
        return JsonSerializer.Deserialize<Dictionary<string, Ceiling>>(File.ReadAllText(path), Json)!;
    }

    /// <summary>Writes the ceilings sorted by template, so a regenerated file diffs cleanly.</summary>
    public static void Save(string path, IReadOnlyDictionary<string, Ceiling> ceilings)
    {
        var sorted = new SortedDictionary<string, Ceiling>(StringComparer.Ordinal);
        foreach (var (template, ceiling) in ceilings)
            sorted[template] = ceiling;
        File.WriteAllText(path, JsonSerializer.Serialize(sorted, Json) + Environment.NewLine);
    }

    /// <summary>
    /// The ceiling for a measurement: half again the measured value, with at least two more queries and a 250 ms floor,
    /// so a page that measures very fast does not fail on runner noise.
    /// </summary>
    public static Ceiling From(int measuredQueries, int measuredMedianMs) =>
        new(
            Math.Max((int)Math.Ceiling(measuredQueries * 1.5), measuredQueries + 2),
            Math.Max((int)Math.Ceiling(measuredMedianMs * 1.5), 250)
        );
}
