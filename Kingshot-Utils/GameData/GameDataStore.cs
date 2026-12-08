using System.Text.Json;
using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.GameData;

/// <summary>A table to write: the same shape as <see cref="GameTable"/> without the stored id and stamps. Row data is plain values (numbers, text, bools, null).</summary>
public sealed record GameTableDraft(
    string Slug,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, string>? Descriptions,
    IReadOnlyList<GameColumn> Columns,
    string? SourceText,
    string? SourceUrl,
    DateOnly? CheckedOn,
    string? LicenseNote,
    int SortOrder,
    IReadOnlyList<GameRowDraft> Rows
);

/// <summary>A table in the admin list: its name, source and size, without its rows.</summary>
public sealed record GameTableSummary(
    string Slug,
    IReadOnlyDictionary<string, string> Names,
    string? SourceText,
    string? SourceUrl,
    DateOnly? CheckedOn,
    int RowCount,
    DateTime UpdatedUtc
)
{
    public string Name(string language) =>
        Names.TryGetValue(language, out var name) && !string.IsNullOrWhiteSpace(name) ? name
        : Names.TryGetValue("en", out var en) && !string.IsNullOrWhiteSpace(en) ? en
        : Slug;
}

public enum GameHistoryKind
{
    Added,
    Changed,
    Removed,
}

/// <summary>One column of a changed row: its old and new text (an empty string is "no value").</summary>
public sealed record GameHistoryChange(string Column, string Old, string New);

/// <summary>One line of a table's change history.</summary>
public sealed record GameHistoryEntry(
    string RowKey,
    GameHistoryKind Kind,
    DateTime ChangedUtc,
    string? ChangedBy,
    IReadOnlyList<GameHistoryChange> Changes
);

public sealed record GameRowDraft(string RowKey, IReadOnlyDictionary<string, object?> Data);

/// <summary>The database side of the game-data tables: read a table, write a whole table with history. The admin grid (S2-7b) writes through the same methods.</summary>
public sealed class GameDataStore(IMySqlDb db, TimeProvider clock)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private sealed record TableRow(
        int Id,
        string Slug,
        string Names,
        string? Descriptions,
        string Columns_Json,
        string? Source_Text,
        string? Source_Url,
        DateTime? Checked_On,
        string? License_Note,
        int Sort_Order,
        DateTime Updated_Utc,
        string? Updated_By
    );

    private sealed record DataRow(string Row_Key, int Position, string Data_Json);

    public async Task<bool> ExistsAsync(string slug, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM game_tables WHERE slug = @slug", new { slug }, ct) > 0;

    public async Task<GameTable?> LoadAsync(string slug, CancellationToken ct = default)
    {
        var t = await db.QuerySingleOrDefaultAsync<TableRow>(
            "SELECT id AS Id, slug AS Slug, CAST(names AS CHAR) AS Names, CAST(descriptions AS CHAR) AS Descriptions, CAST(columns_json AS CHAR) AS Columns_Json, "
                + "source_text AS Source_Text, source_url AS Source_Url, checked_on AS Checked_On, license_note AS License_Note, sort_order AS Sort_Order, "
                + "updated_utc AS Updated_Utc, updated_by AS Updated_By FROM game_tables WHERE slug = @slug",
            new { slug },
            ct: ct
        );
        if (t is null)
            return null;

        var rows = await db.QueryAsync<DataRow>(
            "SELECT row_key AS Row_Key, position AS Position, CAST(data_json AS CHAR) AS Data_Json FROM game_rows WHERE table_id = @id ORDER BY position, row_key",
            new { id = t.Id },
            ct: ct
        );
        return new GameTable(
            t.Id,
            t.Slug,
            ParseMap(t.Names) ?? new Dictionary<string, string>(),
            ParseMap(t.Descriptions),
            ParseColumns(t.Columns_Json),
            t.Source_Text,
            t.Source_Url,
            t.Checked_On is { } on ? DateOnly.FromDateTime(on) : null,
            t.License_Note,
            t.Sort_Order,
            DateTime.SpecifyKind(t.Updated_Utc, DateTimeKind.Utc),
            t.Updated_By,
            rows.Select(r => new GameRow(r.Row_Key, r.Position, ParseData(r.Data_Json))).ToList()
        );
    }

    /// <summary>Creates the table or updates it, and makes its rows exactly the draft's rows. Every added, changed or removed row writes one history line.</summary>
    public async Task SaveAsync(GameTableDraft draft, string? by, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (draft.Rows.GroupBy(r => r.RowKey, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } clash)
            throw new ArgumentException($"Row key '{clash.Key}' appears more than once (keys differ only by case).", nameof(draft));
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await conn.ExecuteAsync(
                    "INSERT INTO game_tables (slug, names, descriptions, columns_json, source_text, source_url, checked_on, license_note, sort_order, updated_utc, updated_by) "
                        + "VALUES (@slug, @names, @descriptions, @columns, @sourceText, @sourceUrl, @checkedOn, @licenseNote, @sortOrder, @now, @by) AS new "
                        + "ON DUPLICATE KEY UPDATE names = new.names, descriptions = new.descriptions, columns_json = new.columns_json, source_text = new.source_text, "
                        + "source_url = new.source_url, checked_on = new.checked_on, license_note = new.license_note, sort_order = new.sort_order, "
                        + "updated_utc = new.updated_utc, updated_by = new.updated_by",
                    new
                    {
                        slug = draft.Slug,
                        names = JsonSerializer.Serialize(draft.Names, Json),
                        descriptions = draft.Descriptions is null ? null : JsonSerializer.Serialize(draft.Descriptions, Json),
                        columns = JsonSerializer.Serialize(draft.Columns, Json),
                        sourceText = draft.SourceText,
                        sourceUrl = draft.SourceUrl,
                        checkedOn = draft.CheckedOn?.ToDateTime(TimeOnly.MinValue),
                        licenseNote = draft.LicenseNote,
                        sortOrder = draft.SortOrder,
                        now,
                        by,
                    },
                    tx
                );
                var id = await conn.ExecuteScalarAsync<int>("SELECT id FROM game_tables WHERE slug = @slug", new { slug = draft.Slug }, tx);
                // The database compares row keys without regard to case, so the reconciliation does too: a key that only changes case updates its row.
                var existing = (
                    await conn.QueryAsync<DataRow>(
                        "SELECT row_key AS Row_Key, position AS Position, CAST(data_json AS CHAR) AS Data_Json FROM game_rows WHERE table_id = @id",
                        new { id },
                        tx
                    )
                ).ToDictionary(r => r.Row_Key, StringComparer.OrdinalIgnoreCase);

                // Worked out here, written below in a few statements instead of two per row: a table of 200 rows was 400 round
                // trips to the database, at every first start (the seeds) and every save in the admin. The history lines keep
                // their order: the draft's rows in order, then the rows that are gone.
                var history = new List<HistoryLine>();
                var rows = new List<RowLine>(draft.Rows.Count);
                foreach (var row in draft.Rows)
                {
                    var json = JsonSerializer.Serialize(row.Data, Json);
                    if (existing.Remove(row.RowKey, out var old))
                    {
                        if (!SameJson(old.Data_Json, json))
                            history.Add(new(row.RowKey, old.Data_Json, json));
                    }
                    else
                    {
                        history.Add(new(row.RowKey, null, json));
                    }

                    rows.Add(new(row.RowKey, rows.Count, json));
                }

                history.AddRange(existing.Values.Select(gone => new HistoryLine(gone.Row_Key, gone.Data_Json, null)));

                foreach (var chunk in history.Chunk(RowsPerStatement))
                {
                    var args = new DynamicParameters(
                        new
                        {
                            id,
                            now,
                            by,
                        }
                    );
                    var values = new System.Text.StringBuilder();
                    for (var i = 0; i < chunk.Length; i++)
                    {
                        values.Append(i == 0 ? "" : ", ").Append($"(@id, @k{i}, @o{i}, @n{i}, @now, @by)");
                        args.Add($"k{i}", chunk[i].RowKey, System.Data.DbType.String);
                        args.Add($"o{i}", chunk[i].OldJson, System.Data.DbType.String);
                        args.Add($"n{i}", chunk[i].NewJson, System.Data.DbType.String);
                    }

                    await conn.ExecuteAsync(
                        "INSERT INTO game_row_history (table_id, row_key, old_json, new_json, changed_utc, changed_by) VALUES " + values,
                        args,
                        tx
                    );
                }

                foreach (var chunk in rows.Chunk(RowsPerStatement))
                {
                    var args = new DynamicParameters(new { id });
                    var values = new System.Text.StringBuilder();
                    for (var i = 0; i < chunk.Length; i++)
                    {
                        values.Append(i == 0 ? "" : ", ").Append($"(@id, @k{i}, @p{i}, @j{i})");
                        args.Add($"k{i}", chunk[i].RowKey, System.Data.DbType.String);
                        args.Add($"p{i}", chunk[i].Position, System.Data.DbType.Int32);
                        args.Add($"j{i}", chunk[i].Json, System.Data.DbType.String);
                    }

                    await conn.ExecuteAsync(
                        "INSERT INTO game_rows (table_id, row_key, position, data_json) VALUES "
                            + values
                            + " AS new "
                            + "ON DUPLICATE KEY UPDATE row_key = new.row_key, position = new.position, data_json = new.data_json",
                        args,
                        tx
                    );
                }

                foreach (var chunk in existing.Values.Select(gone => gone.Row_Key).Chunk(RowsPerStatement))
                    await conn.ExecuteAsync(
                        "DELETE FROM game_rows WHERE table_id = @id AND row_key IN @keys",
                        new { id, keys = chunk },
                        tx
                    );
            },
            ct
        );
    }

    /// <summary>Rows written by one statement: a seeded table is one statement, and a large import stays far below the server's packet and placeholder limits.</summary>
    private const int RowsPerStatement = 500;

    private sealed record HistoryLine(string RowKey, string? OldJson, string? NewJson);

    private sealed record RowLine(string RowKey, int Position, string Json);

    private sealed record ListRow(
        string Slug,
        string Names,
        string? Source_Text,
        string? Source_Url,
        DateTime? Checked_On,
        DateTime Updated_Utc,
        long Row_Count
    );

    private sealed record HistoryDbRow(
        long Id,
        string Row_Key,
        string? Old_Json,
        string? New_Json,
        DateTime Changed_Utc,
        string? Changed_By
    );

    /// <summary>Every table with its row count, in the order the owner set (then by slug), without the rows.</summary>
    public async Task<IReadOnlyList<GameTableSummary>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<ListRow>(
            "SELECT t.slug AS Slug, CAST(t.names AS CHAR) AS Names, t.source_text AS Source_Text, t.source_url AS Source_Url, t.checked_on AS Checked_On, "
                + "t.updated_utc AS Updated_Utc, (SELECT COUNT(*) FROM game_rows r WHERE r.table_id = t.id) AS Row_Count "
                + "FROM game_tables t ORDER BY t.sort_order, t.slug",
            ct: ct
        );
        return rows.Select(r => new GameTableSummary(
                r.Slug,
                ParseMap(r.Names) ?? new Dictionary<string, string>(),
                r.Source_Text,
                r.Source_Url,
                r.Checked_On is { } on ? DateOnly.FromDateTime(on) : null,
                (int)r.Row_Count,
                DateTime.SpecifyKind(r.Updated_Utc, DateTimeKind.Utc)
            ))
            .ToList();
    }

    /// <summary>The latest <paramref name="take"/> changes to a table's rows, newest first.</summary>
    public async Task<IReadOnlyList<GameHistoryEntry>> HistoryAsync(int tableId, int take, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<HistoryDbRow>(
            "SELECT id AS Id, row_key AS Row_Key, CAST(old_json AS CHAR) AS Old_Json, CAST(new_json AS CHAR) AS New_Json, changed_utc AS Changed_Utc, changed_by AS Changed_By "
                + "FROM game_row_history WHERE table_id = @tableId ORDER BY id DESC LIMIT @take",
            new { tableId, take },
            ct: ct
        );
        return rows.Select(r => new GameHistoryEntry(
                r.Row_Key,
                r.Old_Json is null ? GameHistoryKind.Added
                    : r.New_Json is null ? GameHistoryKind.Removed
                    : GameHistoryKind.Changed,
                DateTime.SpecifyKind(r.Changed_Utc, DateTimeKind.Utc),
                r.Changed_By,
                Diff(r.Old_Json, r.New_Json)
            ))
            .ToList();
    }

    private static IReadOnlyList<GameHistoryChange> Diff(string? oldJson, string? newJson)
    {
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> o = oldJson is null
            ? new Dictionary<string, System.Text.Json.JsonElement>()
            : ParseData(oldJson);
        IReadOnlyDictionary<string, System.Text.Json.JsonElement> n = newJson is null
            ? new Dictionary<string, System.Text.Json.JsonElement>()
            : ParseData(newJson);
        return o
            .Keys.Union(n.Keys)
            .Order(StringComparer.Ordinal)
            .Select(k => new GameHistoryChange(
                k,
                o.TryGetValue(k, out var a) ? GameCells.Format(a) : "",
                n.TryGetValue(k, out var b) ? GameCells.Format(b) : ""
            ))
            .Where(c => c.Old != c.New)
            .ToList();
    }

    /// <summary>Deletes history lines older than <paramref name="keepDays"/> days; returns how many.</summary>
    public Task<int> PurgeHistoryAsync(int keepDays, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "DELETE FROM game_row_history WHERE changed_utc < @cutoff",
            new { cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-keepDays) },
            ct
        );

    private static Task History(
        MySqlConnector.MySqlConnection conn,
        MySqlConnector.MySqlTransaction tx,
        int id,
        string key,
        string? oldJson,
        string? newJson,
        DateTime now,
        string? by
    ) =>
        conn.ExecuteAsync(
            "INSERT INTO game_row_history (table_id, row_key, old_json, new_json, changed_utc, changed_by) VALUES (@id, @key, @oldJson, @newJson, @now, @by)",
            new
            {
                id,
                key,
                oldJson,
                newJson,
                now,
                by,
            },
            tx
        );

    private static bool SameJson(string a, string b)
    {
        try
        {
            return JsonSerializer.Serialize(JsonSerializer.Deserialize<SortedDictionary<string, JsonElement>>(a, Json), Json)
                == JsonSerializer.Serialize(JsonSerializer.Deserialize<SortedDictionary<string, JsonElement>>(b, Json), Json);
        }
        catch (JsonException)
        {
            return a == b;
        }
    }

    internal static IReadOnlyDictionary<string, string>? ParseMap(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json);

    internal static IReadOnlyList<GameColumn> ParseColumns(string json) => JsonSerializer.Deserialize<List<GameColumn>>(json, Json) ?? [];

    internal static IReadOnlyDictionary<string, JsonElement> ParseData(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, Json) ?? [];
}

public static class GameTableDraftExtensions
{
    /// <summary>The table as the store would return it (no database): for tests and for code that reads a seed before it is saved.</summary>
    public static GameTable ToTable(this GameTableDraft draft, int id = 0, DateTime? updatedUtc = null) =>
        new(
            id,
            draft.Slug,
            draft.Names,
            draft.Descriptions,
            draft.Columns,
            draft.SourceText,
            draft.SourceUrl,
            draft.CheckedOn,
            draft.LicenseNote,
            draft.SortOrder,
            updatedUtc ?? DateTime.UnixEpoch,
            null,
            draft
                .Rows.Select(
                    (r, i) =>
                        new GameRow(
                            r.RowKey,
                            i,
                            r.Data.ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value, GameDataStore.Json))
                        )
                )
                .ToList()
        );
}
