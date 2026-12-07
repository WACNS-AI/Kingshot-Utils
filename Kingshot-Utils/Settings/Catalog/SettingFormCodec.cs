using System.Globalization;
using System.Text.Json;

namespace Kingshot_Utils.Settings;

/// <summary>Turns the text a form field posts into the JSON of a setting, and a value back into field text.</summary>
public static class SettingFormCodec
{
    /// <summary>The JSON for the posted text, or null (with an error) when the text cannot even be read as that type.</summary>
    public static (string? Json, SettingResult? Error) ToJson(SettingDef def, string raw)
    {
        raw = raw.Trim();
        switch (def.Type)
        {
            case SettingType.Int:
                return int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)
                    ? (i.ToString(CultureInfo.InvariantCulture), null)
                    : (null, SettingResult.Fail(SettingValues.ErrInvalid));
            case SettingType.Decimal:
                return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
                    ? (d.ToString(CultureInfo.InvariantCulture), null)
                    : (null, SettingResult.Fail(SettingValues.ErrInvalid));
            case SettingType.Bool:
                return raw is "true" or "false" ? (raw, null) : (null, SettingResult.Fail(SettingValues.ErrInvalid));
            case SettingType.TextList:
                return (
                    JsonSerializer.Serialize(
                        raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                        SettingValues.Options
                    ),
                    null
                );
            case SettingType.IntList:
                var items = raw.Split([',', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                var numbers = new List<int>();
                foreach (var item in items)
                {
                    if (!int.TryParse(item, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
                        return (null, SettingResult.Fail(SettingValues.ErrInvalid));
                    numbers.Add(n);
                }

                return (JsonSerializer.Serialize(numbers, SettingValues.Options), null);
            case SettingType.Json:
                return (raw, null);
            default: // Text, Enum, TimeOfDay: a JSON string
                return (JsonSerializer.Serialize(raw, SettingValues.Options), null);
        }
    }

    /// <summary>The field text for a value: one item per line for a text list, comma separated for numbers.</summary>
    public static string ToField(SettingDef def, object value) =>
        def.Type switch
        {
            SettingType.Bool => (bool)value ? "true" : "false",
            SettingType.TextList => string.Join('\n', (IReadOnlyList<string>)value),
            SettingType.IntList => string.Join(", ", ((IReadOnlyList<int>)value).Select(x => x.ToString(CultureInfo.InvariantCulture))),
            SettingType.TimeOfDay => ((TimeOnly)value).ToString("HH:mm", CultureInfo.InvariantCulture),
            SettingType.Json => SettingValues.ToJson(def, value),
            SettingType.Decimal => ((decimal)value).ToString(CultureInfo.InvariantCulture),
            SettingType.Int => ((int)value).ToString(CultureInfo.InvariantCulture),
            _ => (string)value,
        };
}
