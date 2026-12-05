using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Theming;

/// <summary>A signed-in player's saved appearance choices.</summary>
public interface IUserPreferenceStore
{
    Task<ThemeId?> GetThemeAsync(long userId, CancellationToken ct);
    Task SetThemeAsync(long userId, ThemeId theme, CancellationToken ct);
}

/// <summary>Stores a player's theme in <c>user_preference</c> (one row per account, removed with the account).</summary>
public sealed class UserPreferenceStore(IMySqlDb db) : IUserPreferenceStore
{
    public async Task<ThemeId?> GetThemeAsync(long userId, CancellationToken ct)
    {
        var theme = await db.QuerySingleOrDefaultAsync<string>(
            "SELECT theme FROM user_preference WHERE user_id = @userId",
            new { userId },
            readOnly: true,
            ct: ct
        );
        return ThemeIds.TryParse(theme, out var id) ? id : null;
    }

    public Task SetThemeAsync(long userId, ThemeId theme, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            INSERT INTO user_preference (user_id, theme, updated_utc) VALUES (@userId, @theme, UTC_TIMESTAMP())
            ON DUPLICATE KEY UPDATE theme = VALUES(theme), updated_utc = VALUES(updated_utc)
            """,
            new { userId, theme = ThemeIds.ToAttr(theme) },
            ct
        );
}
