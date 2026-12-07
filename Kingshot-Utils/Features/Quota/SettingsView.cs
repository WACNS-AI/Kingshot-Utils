using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// A frozen copy of every catalog value (defaults included), read once, with pending values laid over it. Consumers read through it,
/// so an estimate never touches the database and a switch-on check can show the plan "after" without saving.
/// </summary>
public sealed class SettingsView : ISettingsView
{
    private readonly IReadOnlyDictionary<string, object> _values;

    public SettingsView(IReadOnlyDictionary<string, object> values) => _values = values;

    public static async Task<SettingsView> LoadAsync(ISettings settings, IReadOnlyDictionary<string, object>? pending, CancellationToken ct)
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var s in await settings.ListAsync(null, null, ct).ConfigureAwait(false))
            if (!s.Def.Sensitive)
                values[s.Def.Key] = s.Value ?? s.Default;
        if (pending is not null)
            foreach (var (key, value) in pending)
                values[key] = value;
        return new SettingsView(values);
    }

    public T Get<T>(SettingKey<T> key)
    {
        if (_values.TryGetValue(key.Key, out var value))
            return SettingValues.Coerce<T>(value);
        // A key not read at load time (a setting added after, or one a test registered): its catalog default.
        return SettingValues.Coerce<T>(SettingsCatalog.Find(key.Key).Default);
    }
}
