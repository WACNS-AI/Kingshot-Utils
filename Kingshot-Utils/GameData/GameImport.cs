namespace Kingshot_Utils.GameData;

public enum GameImportStatus
{
    Added,
    Changed,
    Unchanged,
    Invalid,
}

/// <summary>One CSV record after checking. <see cref="Errors"/> is empty unless the row is invalid; <see cref="Data"/> is set for a valid row.</summary>
public sealed record GameImportRow(int Line, string Key, GameImportStatus Status, IReadOnlyList<GameCellError> Errors, IReadOnlyDictionary<string, object?>? Data);

/// <summary>
/// The result of checking a CSV against a table. <see cref="Error"/> is a file-level problem (code, with <see cref="ErrorDetail"/> naming the column
/// or number); when it is set there are no rows. <see cref="Draft"/> is the table with the file merged in, and exists only when nothing is invalid.
/// </summary>
public sealed record GameImportPreview(string? Error, string? ErrorDetail, IReadOnlyList<GameImportRow> Rows, GameTableDraft? Draft)
{
    public int Count(GameImportStatus status) => Rows.Count(r => r.Status == status);

    public bool CanApply => Error is null && Draft is not null && Rows.Count > 0 && Count(GameImportStatus.Invalid) == 0;

    public static GameImportPreview Failed(string error, string? detail = null) => new(error, detail, [], null);
}

/// <summary>
/// Checks a CSV against a table without saving anything, so the owner can see the added, changed, unchanged and invalid rows first. The import
/// is a merge: rows the file does not mention stay. Everything is checked; the file can be applied only when every row is valid (all or nothing).
/// </summary>
public static class GameImport
{
    public const int MaxKeyLength = 80;

    public static GameImportPreview Plan(GameTable table, string csv, int maxRows)
    {
        var records = GameCsv.Parse(csv, maxRows + 2);
        if (records is null)
            return GameImportPreview.Failed("BadQuote");
        if (records.Count == 0)
            return GameImportPreview.Failed("Empty");
        if (records.Count - 1 > maxRows)
            return GameImportPreview.Failed("TooManyRows", maxRows.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // The header: row_key plus every column once, in any order. A file with a column the table does not have is refused, not guessed at.
        var header = records[0].Cells.Select(h => h.Trim()).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in header)
            if (!seen.Add(h))
                return GameImportPreview.Failed("DuplicateColumn", h);
        var keyIndex = header.FindIndex(h => string.Equals(h, GameCsv.KeyColumn, StringComparison.OrdinalIgnoreCase));
        if (keyIndex < 0)
            return GameImportPreview.Failed("NoKeyColumn");
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in table.Columns)
        {
            var at = header.FindIndex(h => string.Equals(h, c.Key, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
                return GameImportPreview.Failed("MissingColumn", c.Key);
            index[c.Key] = at;
        }

        var unknown = header.Where((h, i) => i != keyIndex && !index.ContainsValue(i)).FirstOrDefault();
        if (unknown is not null)
            return GameImportPreview.Failed("UnknownColumn", unknown);

        var existing = table.Rows.ToDictionary(r => r.RowKey, StringComparer.OrdinalIgnoreCase);
        var keysInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<GameImportRow>();
        var changes = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        var newKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (line, cells) in records.Skip(1))
        {
            var errors = new List<GameCellError>();
            string Cell(int i) => i < cells.Count ? cells[i] : "";
            if (cells.Count != header.Count)
                errors.Add(new GameCellError("", "CellCount"));

            var key = GameCsv.Unsafe(Cell(keyIndex).Trim());
            if (key.Length == 0)
                errors.Add(new GameCellError(GameCsv.KeyColumn, "Required"));
            else if (key.Length > MaxKeyLength)
                errors.Add(new GameCellError(GameCsv.KeyColumn, "KeyTooLong"));
            else if (key.Any(char.IsControl))
                errors.Add(new GameCellError(GameCsv.KeyColumn, "KeyBad"));
            else if (!keysInFile.Add(key))
                errors.Add(new GameCellError(GameCsv.KeyColumn, "DuplicateKey"));

            var data = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var c in table.Columns)
            {
                var raw = Cell(index[c.Key]);
                if (c.Type == GameColumnTypes.Text)
                    raw = GameCsv.Unsafe(raw);
                if (GameCells.TryParse(c, raw, out var value, out var error))
                    data[c.Key] = value;
                else
                    errors.Add(new GameCellError(c.Key, error!));
            }

            if (errors.Count > 0)
            {
                rows.Add(new GameImportRow(line, key, GameImportStatus.Invalid, errors, null));
                continue;
            }

            GameImportStatus status;
            if (existing.TryGetValue(key, out var old))
            {
                var same = string.Equals(old.RowKey, key, StringComparison.Ordinal)
                    && table.Columns.All(c => GameCells.Same(old.Data.TryGetValue(c.Key, out var v) ? v : null, data[c.Key]));
                status = same ? GameImportStatus.Unchanged : GameImportStatus.Changed;
                if (!same)
                    changes[old.RowKey] = data;
                if (!same && !string.Equals(old.RowKey, key, StringComparison.Ordinal))
                    newKeys[old.RowKey] = key;
            }
            else
            {
                status = GameImportStatus.Added;
            }

            rows.Add(new GameImportRow(line, key, status, [], data));
        }

        if (rows.Any(r => r.Status == GameImportStatus.Invalid))
            return new GameImportPreview(null, null, rows, null);

        // The merge: every stored row stays in its place (replaced when the file changes it), then the new rows follow in file order.
        var merged = new List<GameRowDraft>();
        foreach (var r in table.Rows)
        {
            if (changes.TryGetValue(r.RowKey, out var data))
                merged.Add(new GameRowDraft(newKeys.GetValueOrDefault(r.RowKey, r.RowKey), data));
            else
                merged.Add(GameDataEditor.ToDraft(r, table.Columns));
        }

        merged.AddRange(rows.Where(r => r.Status == GameImportStatus.Added).Select(r => new GameRowDraft(r.Key, r.Data!)));
        return new GameImportPreview(null, null, rows, GameDataEditor.Draft(table, merged));
    }
}
