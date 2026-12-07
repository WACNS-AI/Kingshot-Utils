using System.Reflection;

namespace Kingshot_Utils.Settings;

/// <summary>
/// Every setting of the new store. A feature adds its settings with one static list marked <see cref="SettingDefinitionsAttribute"/>;
/// nothing central is edited. The same list reaches DI as <c>IEnumerable&lt;SettingDef&gt;</c>.
/// </summary>
public static class SettingsCatalog
{
    private static readonly Lazy<IReadOnlyList<SettingDef>> All_ = new(Discover);
    private static readonly Lazy<IReadOnlyDictionary<string, SettingDef>> Index = new(() => All_.Value.ToDictionary(d => d.Key, StringComparer.Ordinal));

    public static IReadOnlyList<SettingDef> All => All_.Value;

    /// <summary>The definition for a key; throws for a key that is not in the catalog.</summary>
    public static SettingDef Find(string key) =>
        Index.Value.TryGetValue(key, out var def) ? def : throw new KeyNotFoundException($"'{key}' is not a catalog setting.");

    public static SettingDef? TryFind(string key) => Index.Value.GetValueOrDefault(key);

    private static IReadOnlyList<SettingDef> Discover()
    {
        var found = new List<SettingDef>();
        foreach (var type in typeof(SettingsCatalog).Assembly.GetTypes().Where(t => t is { IsAbstract: true, IsSealed: true }))
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var p in type.GetProperties(flags).Where(p => p.GetCustomAttribute<SettingDefinitionsAttribute>() is not null))
                found.AddRange((IEnumerable<SettingDef>)p.GetValue(null)!);
            foreach (var m in type.GetMethods(flags).Where(m => m.GetCustomAttribute<SettingDefinitionsAttribute>() is not null))
                found.AddRange((IEnumerable<SettingDef>)m.Invoke(null, null)!);
        }
        return found;
    }
}
