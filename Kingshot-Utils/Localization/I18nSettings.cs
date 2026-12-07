using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Localization;

/// <summary>The language settings (section 8 of the S8 design): number styles per language and the resource audit.</summary>
public static class I18nSettings
{
    public static readonly SettingKey<JsonElement> NumberStyleList = new("i18n.number_styles");
    public static readonly SettingKey<IReadOnlyList<string>> SameAsEnglishOk = new("i18n.audit.same_as_english_ok");
    public static readonly SettingKey<int> AuditCacheMinutes = new("i18n.audit.cache_minutes");
    public static readonly SettingKey<bool> AuditInQueue = new("i18n.audit.in_queue");

    public const string Group = "i18n";

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(
            NumberStyleList.Key,
            SettingType.Json,
            JsonDocument.Parse("""{"ar":{"digits":"latin","decimal":".","group":",","negative":"-"}}""").RootElement.Clone(),
            Group,
            "Setting.i18n.number_styles.Label",
            "Setting.i18n.number_styles.Help",
            Validate: v => LanguageNumberStyles.Validate((JsonElement)v)
        ),
        new(
            SameAsEnglishOk.Key,
            SettingType.TextList,
            (IReadOnlyList<string>)["Brand.", "Num.", "Lang."],
            Group,
            "Setting.i18n.audit.same_as_english_ok.Label",
            "Setting.i18n.audit.same_as_english_ok.Help",
            Max: 50
        ),
        new(AuditCacheMinutes.Key, SettingType.Int, 10, Group, "Setting.i18n.audit.cache_minutes.Label", "Setting.i18n.audit.cache_minutes.Help", Min: 0, Max: 120, Unit: "min"),
        new(AuditInQueue.Key, SettingType.Bool, true, Group, "Setting.i18n.audit.in_queue.Label", "Setting.i18n.audit.in_queue.Help"),
    ];
}
