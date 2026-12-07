namespace Kingshot_Utils.Settings;

/// <summary>Short constructors for the settings that were constants in code (S2-2). Label and help are <c>Settings.Def.{key}.Label</c> and <c>.Help</c>.</summary>
internal static class SweepDefs
{
    private static (string Label, string Help) Texts(string key) => ($"Settings.Def.{key}.Label", $"Settings.Def.{key}.Help");

    public static SettingDef Int(string key, int value, string group, int min, int max, string? unit = null)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.Int, value, group, label, help, Min: min, Max: max, Unit: unit);
    }

    public static SettingDef Bool(string key, bool value, string group)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.Bool, value, group, label, help);
    }

    public static SettingDef IntList(string key, IReadOnlyList<int> value, string group, int min, int max, Func<object, string?>? validate = null)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.IntList, value, group, label, help, Min: min, Max: max, Validate: validate);
    }

    public static SettingDef TextList(string key, IReadOnlyList<string> value, string group, int minItems, int maxItems, Func<object, string?>? validate = null)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.TextList, value, group, label, help, Min: minItems, Max: maxItems, Validate: validate);
    }

    public static SettingDef Text(string key, string value, string group, int maxLength, Func<object, string?>? validate = null)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.Text, value, group, label, help, Min: 1, Max: maxLength, Validate: validate);
    }

    public static SettingDef Json(string key, System.Text.Json.JsonElement value, string group, Func<object, string?>? validate = null)
    {
        var (label, help) = Texts(key);
        return new SettingDef(key, SettingType.Json, value, group, label, help, Validate: validate);
    }

    /// <summary>The list must rise strictly (no repeats) and hold between <paramref name="min"/> and <paramref name="max"/> numbers.</summary>
    public static Func<object, string?> Ascending(int min, int max) =>
        v =>
        {
            var list = (IReadOnlyList<int>)v;
            if (list.Count < min || list.Count > max)
                return "Settings.Error.ListLength";
            for (var i = 1; i < list.Count; i++)
                if (list[i] <= list[i - 1])
                    return "Settings.Error.Ascending";
            return null;
        };

    /// <summary>Each text must be one of <paramref name="allowed"/>, and none may repeat.</summary>
    public static Func<object, string?> OneOf(IReadOnlyCollection<string> allowed) =>
        v =>
        {
            var list = (IReadOnlyList<string>)v;
            if (list.Any(i => !allowed.Contains(i, StringComparer.Ordinal)))
                return "Settings.Error.UnknownItem";
            return list.Distinct(StringComparer.Ordinal).Count() == list.Count ? null : "Settings.Error.Repeated";
        };
}
