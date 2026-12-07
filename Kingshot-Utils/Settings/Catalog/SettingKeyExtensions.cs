namespace Kingshot_Utils.Settings;

/// <summary>Helpers for code that reads a catalog setting but may run without the store (a unit test, a static helper).</summary>
public static class SettingKeyExtensions
{
    /// <summary>The catalog default of a key (the value that applies until the owner overrides it).</summary>
    public static T DefaultOf<T>(this SettingKey<T> key) => SettingValues.Coerce<T>(SettingsCatalog.Find(key.Key).Default);

    /// <summary>The current value from the snapshot, or the catalog default when there is no store.</summary>
    public static T ValueOf<T>(this ISettings? settings, SettingKey<T> key) => settings is null ? key.DefaultOf() : settings.Current(key);
}
