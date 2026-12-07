using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.GameData;

/// <summary>The kinds of value a column holds (§6.5): whole numbers, big numbers, text, yes/no, and durations in seconds.</summary>
public static class GameColumnTypes
{
    public const string Int = "int";
    public const string Long = "long";
    public const string Text = "text";
    public const string Bool = "bool";
    public const string Seconds = "seconds";

    public static readonly IReadOnlyList<string> All = [Int, Long, Text, Bool, Seconds];
}

/// <summary>One column of a table. <c>LabelKey</c> is a resource key (English and Arabic text); <c>Unit</c> is optional and shown after a value.</summary>
public sealed record GameColumn(string Key, string Type, string? LabelKey = null, string? Unit = null, bool Required = false);

/// <summary>
/// One row. A value that is missing or null in <see cref="Data"/> reads as null from the typed getters, so a page can hide
/// what it does not know instead of showing a zero.
/// </summary>
public sealed record GameRow(string RowKey, int Position, IReadOnlyDictionary<string, JsonElement> Data)
{
    public bool Has(string column) => Data.TryGetValue(column, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    public long? Long(string column) =>
        Data.TryGetValue(column, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n
        : Data.TryGetValue(column, out var s) && s.ValueKind == JsonValueKind.String && long.TryParse(s.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed
        : null;

    public int? Int(string column) => Long(column) is { } n and >= int.MinValue and <= int.MaxValue ? (int)n : null;

    public string? Text(string column) =>
        Data.TryGetValue(column, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    public bool? Bool(string column) =>
        Data.TryGetValue(column, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}

/// <summary>A game table with its columns and every row, in row order.</summary>
public sealed record GameTable(
    int Id,
    string Slug,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, string>? Descriptions,
    IReadOnlyList<GameColumn> Columns,
    string? SourceText,
    string? SourceUrl,
    DateOnly? CheckedOn,
    string? LicenseNote,
    int SortOrder,
    DateTime UpdatedUtc,
    string? UpdatedBy,
    IReadOnlyList<GameRow> Rows
)
{
    public GameRow? Row(string rowKey) => Rows.FirstOrDefault(r => string.Equals(r.RowKey, rowKey, StringComparison.Ordinal));

    /// <summary>The name in a language, else English, else the slug.</summary>
    public string Name(string language) =>
        Names.TryGetValue(language, out var name) && !string.IsNullOrWhiteSpace(name) ? name
        : Names.TryGetValue("en", out var en) && !string.IsNullOrWhiteSpace(en) ? en
        : Slug;

    /// <summary>True when the "checked on" date is older than <paramref name="staleAfterDays"/> (a table never checked is stale too).</summary>
    public bool IsStale(DateOnly today, int staleAfterDays) => CheckedOn is not { } checkedOn || today.DayNumber - checkedOn.DayNumber > staleAfterDays;
}

/// <summary>Raised after a table (or its rows) was saved. <c>IGameData</c> drops its cached copy of the slug.</summary>
public sealed record GameTableChanged(string Slug, DateTime OccurredUtc) : IDomainEvent;
