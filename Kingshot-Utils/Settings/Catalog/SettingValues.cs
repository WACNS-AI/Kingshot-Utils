using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kingshot_Utils.Settings;

/// <summary>Reads, checks and writes the JSON of a catalog value. Pure: no database, no clock.</summary>
public static class SettingValues
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string ErrInvalid = "Settings.Error.Invalid";
    public const string ErrTooLow = "Settings.Error.TooLow";
    public const string ErrTooHigh = "Settings.Error.TooHigh";
    public const string ErrNotAllowed = "Settings.Error.NotAllowed";
    public const string ErrUnknownKey = "Settings.Error.UnknownKey";
    public const string ErrRetired = "Settings.Error.Retired";

    /// <summary>Parses <paramref name="json"/> to the canonical CLR value of the definition and checks it. Returns the error key (and its arguments) or null.</summary>
    public static (object? Value, SettingResult? Error) Parse(SettingDef def, string json)
    {
        object value;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var e = doc.RootElement;
            switch (def.Type)
            {
                case SettingType.Int:
                    if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out var i))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = i;
                    break;
                case SettingType.Decimal:
                    if (e.ValueKind != JsonValueKind.Number || !e.TryGetDecimal(out var d))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = d;
                    break;
                case SettingType.Bool:
                    if (e.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = e.GetBoolean();
                    break;
                case SettingType.Text:
                case SettingType.Enum:
                    if (e.ValueKind != JsonValueKind.String)
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = e.GetString()!;
                    break;
                case SettingType.TimeOfDay:
                    if (e.ValueKind != JsonValueKind.String || !TimeOnly.TryParseExact(e.GetString(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = t;
                    break;
                case SettingType.TextList:
                    if (e.ValueKind != JsonValueKind.Array || e.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = e.EnumerateArray().Select(x => x.GetString()!).ToArray();
                    break;
                case SettingType.IntList:
                    if (e.ValueKind != JsonValueKind.Array || e.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Number || !x.TryGetInt32(out _)))
                        return (null, SettingResult.Fail(ErrInvalid));
                    value = e.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    break;
                case SettingType.Json:
                    value = e.Clone();
                    break;
                default:
                    return (null, SettingResult.Fail(ErrInvalid));
            }
        }
        catch (JsonException)
        {
            return (null, SettingResult.Fail(ErrInvalid));
        }

        var error = Check(def, value);
        return error is null ? (value, null) : (null, error);
    }

    /// <summary>Checks a CLR value against the definition's allowed values, range and extra rule.</summary>
    public static SettingResult? Check(SettingDef def, object value)
    {
        if (def.Type == SettingType.Enum && def.Allowed is { } allowed && !allowed.Contains((string)value, StringComparer.Ordinal))
            return SettingResult.Fail(ErrNotAllowed, string.Join(", ", allowed));

        IEnumerable<double> measured = def.Type switch
        {
            SettingType.Int => [(int)value],
            SettingType.Decimal => [(double)(decimal)value],
            SettingType.Text => [((string)value).Length],
            SettingType.TextList => [((IReadOnlyList<string>)value).Count],
            SettingType.IntList => ((IReadOnlyList<int>)value).Select(x => (double)x),
            _ => [],
        };
        foreach (var m in measured)
        {
            if (def.Min is { } min && m < min)
                return SettingResult.Fail(ErrTooLow, min.ToString(CultureInfo.InvariantCulture));
            if (def.Max is { } max && m > max)
                return SettingResult.Fail(ErrTooHigh, max.ToString(CultureInfo.InvariantCulture));
        }

        return def.Validate?.Invoke(value) is { } key ? SettingResult.Fail(key) : null;
    }

    /// <summary>The canonical JSON of a value.</summary>
    public static string ToJson(SettingDef def, object value) =>
        def.Type switch
        {
            SettingType.TimeOfDay => JsonSerializer.Serialize(((TimeOnly)value).ToString("HH:mm", CultureInfo.InvariantCulture), Options),
            SettingType.Json => ((JsonElement)value).GetRawText(),
            _ => JsonSerializer.Serialize(value, value.GetType(), Options),
        };

    /// <summary>Whether two values of the definition's type are the same.</summary>
    public static bool Same(SettingDef def, object a, object b) => ToJson(def, a) == ToJson(def, b);

    /// <summary>Converts a value to the type a <see cref="SettingKey{T}"/> asks for (numbers convert; anything else must match).</summary>
    public static T Coerce<T>(object value)
    {
        if (value is T t)
            return t;
        if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(typeof(T)))
            return (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
        if (value is IReadOnlyList<string> or IReadOnlyList<int> && typeof(T).IsAssignableFrom(value.GetType()))
            return (T)value;
        throw new InvalidCastException($"A setting value of {value.GetType().Name} cannot be read as {typeof(T).Name}.");
    }
}
