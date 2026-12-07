using System.Globalization;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.GameData;

/// <summary>The outcome of an edit: saved, or the problems found (nothing is saved then). A problem with <c>Column</c> empty belongs to the whole form.</summary>
public sealed record GameEditResult(bool Ok, IReadOnlyList<GameCellError> Errors)
{
    public static readonly GameEditResult Saved = new(true, []);

    public static GameEditResult Failed(params GameCellError[] errors) => new(false, errors);
}

/// <summary>What the "Source" form sends: the same fields as the table's own, as text.</summary>
public sealed record GameSourceEdit(string? SourceText, string? SourceUrl, string? CheckedOn, string? LicenseNote);

/// <summary>
/// Every change the admin pages make to a game table goes through here: the checks, then <see cref="GameDataStore.SaveAsync"/> (which writes the
/// history and compares row keys without regard to case), then <see cref="GameTableChanged"/> so the cached copy is dropped. A table is read
/// fresh from the database for each edit, never from the cache.
/// </summary>
public sealed class GameDataEditor(GameDataStore store, IDomainEventPublisher events, TimeProvider clock)
{
    public const int MaxTextLength = 300;

    // One edit at a time per table: each edit reads the whole table and writes it back, so two overlapping edits would undo each other.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    private async Task<GameEditResult> LockedAsync(string slug, Func<Task<GameEditResult>> work, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(slug, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            return await work();
        }
        finally
        {
            gate.Release();
        }
    }

    public static GameRowDraft ToDraft(GameRow row, IReadOnlyList<GameColumn> columns) =>
        new(row.RowKey, columns.ToDictionary(c => c.Key, c => Value(row, c), StringComparer.Ordinal));

    public static GameTableDraft Draft(GameTable t, IReadOnlyList<GameRowDraft> rows) =>
        new(t.Slug, t.Names, t.Descriptions, t.Columns, t.SourceText, t.SourceUrl, t.CheckedOn, t.LicenseNote, t.SortOrder, rows);

    // Rows read back from the store hold JSON; the draft wants plain values, and a value that does not fit its column type is kept as written.
    private static object? Value(GameRow row, GameColumn c)
    {
        if (!row.Has(c.Key))
            return null;
        return c.Type switch
        {
            GameColumnTypes.Int => row.Int(c.Key) is { } i ? i : GameCells.Format(row, c.Key),
            GameColumnTypes.Long or GameColumnTypes.Seconds => row.Long(c.Key) is { } l ? l : GameCells.Format(row, c.Key),
            GameColumnTypes.Bool => row.Bool(c.Key) is { } b ? b : GameCells.Format(row, c.Key),
            _ => GameCells.Format(row, c.Key),
        };
    }

    public Task<GameEditResult> SaveSourceAsync(string slug, GameSourceEdit edit, string? by, CancellationToken ct) =>
        LockedAsync(slug, () => SaveSourceCoreAsync(slug, edit, by, ct), ct);

    private async Task<GameEditResult> SaveSourceCoreAsync(string slug, GameSourceEdit edit, string? by, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return GameEditResult.Failed(new GameCellError("", "NoTable"));

        var errors = new List<GameCellError>();
        string? Clean(string? v, string column)
        {
            v = v?.Trim();
            if (string.IsNullOrEmpty(v))
                return null;
            if (v.Length > MaxTextLength)
                errors.Add(new GameCellError(column, "TooLong"));
            return v;
        }

        var text = Clean(edit.SourceText, "source_text");
        var url = Clean(edit.SourceUrl, "source_url");
        var license = Clean(edit.LicenseNote, "license_note");
        if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
            errors.Add(new GameCellError("source_url", "BadUrl"));
        DateOnly? checkedOn = null;
        if (!string.IsNullOrWhiteSpace(edit.CheckedOn))
        {
            if (DateOnly.TryParseExact(edit.CheckedOn.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                checkedOn = d;
            else
                errors.Add(new GameCellError("checked_on", "BadDate"));
        }

        if (errors.Count > 0)
            return new GameEditResult(false, errors);

        var draft = Draft(table, table.Rows.Select(r => ToDraft(r, table.Columns)).ToList()) with { SourceText = text, SourceUrl = url, CheckedOn = checkedOn, LicenseNote = license };
        await SaveAsync(draft, by, ct);
        return GameEditResult.Saved;
    }

    /// <summary>Adds a row (<paramref name="originalKey"/> null) or changes one (its key stays). Cells are the form's text, checked by the column types.</summary>
    public Task<GameEditResult> SaveRowAsync(string slug, string? originalKey, string? key, IReadOnlyDictionary<string, string?> cells, string? by, CancellationToken ct) =>
        LockedAsync(slug, () => SaveRowCoreAsync(slug, originalKey, key, cells, by, ct), ct);

    private async Task<GameEditResult> SaveRowCoreAsync(string slug, string? originalKey, string? key, IReadOnlyDictionary<string, string?> cells, string? by, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return GameEditResult.Failed(new GameCellError("", "NoTable"));

        var errors = new List<GameCellError>();
        var rowKey = (originalKey ?? key ?? "").Trim();
        if (rowKey.Length == 0)
            errors.Add(new GameCellError(GameCsv.KeyColumn, "Required"));
        else if (rowKey.Length > GameImport.MaxKeyLength)
            errors.Add(new GameCellError(GameCsv.KeyColumn, "KeyTooLong"));
        else if (rowKey.Any(char.IsControl))
            errors.Add(new GameCellError(GameCsv.KeyColumn, "KeyBad"));

        var rows = table.Rows.Select(r => ToDraft(r, table.Columns)).ToList();
        var at = rows.FindIndex(r => string.Equals(r.RowKey, rowKey, StringComparison.OrdinalIgnoreCase));
        if (originalKey is null && at >= 0)
            errors.Add(new GameCellError(GameCsv.KeyColumn, "KeyTaken"));
        if (originalKey is not null && at < 0)
            errors.Add(new GameCellError("", "NoRow"));

        var data = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var c in table.Columns)
        {
            cells.TryGetValue(c.Key, out var raw);
            if (GameCells.TryParse(c, raw, out var value, out var error))
                data[c.Key] = value;
            else
                errors.Add(new GameCellError(c.Key, error!));
        }

        if (errors.Count > 0)
            return new GameEditResult(false, errors);

        if (at >= 0)
            rows[at] = new GameRowDraft(rows[at].RowKey, data);
        else
            rows.Add(new GameRowDraft(rowKey, data));
        await SaveAsync(Draft(table, rows), by, ct);
        return GameEditResult.Saved;
    }

    public Task<GameEditResult> DeleteRowAsync(string slug, string key, string? by, CancellationToken ct) =>
        LockedAsync(slug, () => DeleteRowCoreAsync(slug, key, by, ct), ct);

    private async Task<GameEditResult> DeleteRowCoreAsync(string slug, string key, string? by, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return GameEditResult.Failed(new GameCellError("", "NoTable"));
        var rows = table.Rows.Where(r => !string.Equals(r.RowKey, key, StringComparison.OrdinalIgnoreCase)).Select(r => ToDraft(r, table.Columns)).ToList();
        if (rows.Count == table.Rows.Count)
            return GameEditResult.Failed(new GameCellError("", "NoRow"));
        await SaveAsync(Draft(table, rows), by, ct);
        return GameEditResult.Saved;
    }

    /// <summary>Checks the CSV against the stored table now. Nothing is saved.</summary>
    public async Task<(GameTable? Table, GameImportPreview Preview)> PreviewAsync(string slug, string csv, int maxRows, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return (null, GameImportPreview.Failed("NoTable"));
        return (table, GameImport.Plan(table, csv, maxRows));
    }

    /// <summary>Checks the CSV again and saves it when every row is valid; otherwise saves nothing and returns the preview.</summary>
    public async Task<GameImportPreview> ApplyImportAsync(string slug, string csv, int maxRows, string? by, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(slug, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var (_, preview) = await PreviewAsync(slug, csv, maxRows, ct);
            if (!preview.CanApply)
                return preview;
            await SaveAsync(preview.Draft!, by, ct);
            return preview;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task SaveAsync(GameTableDraft draft, string? by, CancellationToken ct)
    {
        await store.SaveAsync(draft, by, ct);
        await events.PublishAsync(new GameTableChanged(draft.Slug, clock.GetUtcNow().UtcDateTime), ct);
    }
}
