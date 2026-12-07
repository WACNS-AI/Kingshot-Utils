namespace Kingshot_Utils.GameData;

/// <summary>Reads the game-data tables (§6.5). Tables are cached in memory and reloaded after a <see cref="GameTableChanged"/>.</summary>
public interface IGameData
{
    /// <summary>The table with all its rows, or null when no table has this slug.</summary>
    Task<GameTable?> GetAsync(string slug, CancellationToken ct = default);

    /// <summary>One row, or null when the table or the row is missing: the caller shows "not available" and never a made-up number.</summary>
    Task<GameRow?> RowAsync(string slug, string rowKey, CancellationToken ct = default);

    /// <summary>Where a table's figures come from, so a page can credit them. All three are null for a missing table.</summary>
    Task<(string? Text, string? Url, DateOnly? CheckedOn)> SourceOfAsync(string slug, CancellationToken ct = default);
}
