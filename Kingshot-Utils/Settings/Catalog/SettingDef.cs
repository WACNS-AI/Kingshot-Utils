namespace Kingshot_Utils.Settings;

/// <summary>
/// The shape of a catalog setting. The CLR type of a value (and of <see cref="SettingDef.Default"/>) follows the type:
/// <see cref="Int"/> int, <see cref="Decimal"/> decimal, <see cref="Bool"/> bool, <see cref="Text"/> string,
/// <see cref="TextList"/> <c>IReadOnlyList&lt;string&gt;</c>, <see cref="IntList"/> <c>IReadOnlyList&lt;int&gt;</c>,
/// <see cref="Enum"/> string (one of <see cref="SettingDef.Allowed"/>), <see cref="TimeOfDay"/> <see cref="TimeOnly"/>,
/// <see cref="Json"/> <see cref="System.Text.Json.JsonElement"/>.
/// </summary>
public enum SettingType
{
    Int,
    Decimal,
    Bool,
    Text,
    TextList,
    IntList,
    Enum,
    TimeOfDay,
    Json,
}

/// <summary>
/// One setting in the catalog. <c>Min</c>/<c>Max</c> bound the number for <c>Int</c> and <c>Decimal</c>, the length for <c>Text</c>,
/// the item count for <c>TextList</c> and every item for <c>IntList</c>. <c>Validate</c> is an extra rule on the parsed value: it
/// returns a resource key for the error, or null when the value is fine. A retired key (§6.4) is hidden and refuses writes.
/// </summary>
public sealed record SettingDef(
    string Key,
    SettingType Type,
    object Default,
    string Group,
    string LabelKey,
    string HelpKey,
    double? Min = null,
    double? Max = null,
    IReadOnlyList<string>? Allowed = null,
    string? Unit = null,
    bool Sensitive = false,
    Func<object, string?>? Validate = null,
    bool Retired = false
);

/// <summary>A typed handle on a catalog key; constants live next to their feature (for example <c>InsightSettings.TrendSurgePlayer</c>).</summary>
public sealed record SettingKey<T>(string Key);

/// <summary>Marks a static property or method returning <c>IEnumerable&lt;SettingDef&gt;</c>: one list per feature, found by <see cref="SettingsCatalog"/>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Method)]
public sealed class SettingDefinitionsAttribute : Attribute;
