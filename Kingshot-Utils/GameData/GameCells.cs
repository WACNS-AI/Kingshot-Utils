using System.Globalization;
using System.Text.Json;

namespace Kingshot_Utils.GameData;

/// <summary>One cell's problem: the column it is in and a short code (<c>Required</c>, <c>NotInt</c>, <c>NotLong</c>, <c>NotBool</c>, <c>Negative</c>) the page turns into text.</summary>
public sealed record GameCellError(string Column, string Code);

/// <summary>Reads and writes one cell by its column type. The grid and the CSV import share these rules, so a value that one accepts the other accepts too.</summary>
public static class GameCells
{
    /// <summary>Reads text as the column's type. An empty cell is null (an error when the column is required). Numbers are plain digits with an optional sign: no thousands separators, no formulas.</summary>
    public static bool TryParse(GameColumn column, string? text, out object? value, out string? error)
    {
        value = null;
        error = null;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            if (column.Required)
                error = "Required";
            return error is null;
        }

        switch (column.Type)
        {
            case GameColumnTypes.Int:
                if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i))
                {
                    value = i;
                    return true;
                }
                error = "NotInt";
                return false;
            case GameColumnTypes.Long:
                if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
                {
                    value = l;
                    return true;
                }
                error = "NotLong";
                return false;
            case GameColumnTypes.Seconds:
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var s))
                {
                    error = "NotLong";
                    return false;
                }
                if (s < 0)
                {
                    error = "Negative";
                    return false;
                }
                value = s;
                return true;
            case GameColumnTypes.Bool:
                switch (text.ToLowerInvariant())
                {
                    case "true" or "1" or "yes":
                        value = true;
                        return true;
                    case "false" or "0" or "no":
                        value = false;
                        return true;
                    default:
                        error = "NotBool";
                        return false;
                }
            default:
                value = text;
                return true;
        }
    }

    /// <summary>The cell as plain text: numbers in invariant digits, bools as <c>true</c>/<c>false</c>, a missing value as an empty string.</summary>
    public static string Format(JsonElement? value) =>
        value is not { } v ? ""
        : v.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => v.GetRawText(),
        };

    public static string Format(GameRow row, string column) => Format(row.Data.TryGetValue(column, out var v) ? v : null);

    /// <summary>True when the stored cell and the new value say the same thing (a missing cell and null are the same).</summary>
    public static bool Same(JsonElement? stored, object? value)
    {
        var storedNull = stored is not { } s || s.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
        if (storedNull || value is null)
            return storedNull && value is null;
        return stored!.Value.GetRawText() == JsonSerializer.SerializeToElement(value, GameDataStore.Json).GetRawText();
    }
}
