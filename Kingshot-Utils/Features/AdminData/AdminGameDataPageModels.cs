using Kingshot_Utils.GameData;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>The status of a table's source: checked recently, never checked, or checked longer ago than the limit.</summary>
public enum GameTableStatus
{
    Ok,
    NeverChecked,
    Stale,
}

public sealed record GameDataListVm(IReadOnlyList<GameTableSummary> Tables, string Language, int StaleAfterDays, DateOnly Today)
{
    public GameTableStatus StatusOf(GameTableSummary t) =>
        t.CheckedOn is not { } on ? GameTableStatus.NeverChecked
        : Today.DayNumber - on.DayNumber > StaleAfterDays ? GameTableStatus.Stale
        : GameTableStatus.Ok;
}

/// <summary>One table's page. <see cref="Typed"/> and <see cref="Errors"/> hold what the owner typed and what was wrong with it when a form is shown again.</summary>
public sealed record GameTableVm(
    GameTable Table,
    string Language,
    Paged<GameRow> Rows,
    string? EditKey,
    IReadOnlyDictionary<string, string?> Typed,
    IReadOnlyList<GameCellError> Errors,
    GameSourceEdit Source,
    IReadOnlyList<GameHistoryEntry> History,
    GameTableStatus Status,
    int StaleAfterDays,
    string? Done
)
{
    public string? ErrorFor(string column) => Errors.FirstOrDefault(e => e.Column == column)?.Code;
}

/// <summary>The import page: the upload form, or the preview of an uploaded file. <see cref="Token"/> names the held copy of the file for the Apply step.</summary>
public sealed record GameImportVm(GameTable Table, string Language, GameImportPreview? Preview, string? Token, string? Error, string? ErrorDetail, int MaxRows, int MaxKb);
