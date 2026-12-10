using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>The format a signed-in player last copied in, kept in <c>user_preference.chat_format</c>.</summary>
public interface IChatFormatStore
{
    Task<ChatFormat?> GetAsync(long userId, CancellationToken ct);

    Task SetAsync(long userId, ChatFormat format, CancellationToken ct);
}

/// <summary>One row per account (removed with the account). The row may not exist yet, so an insert also sets the theme column, which is not nullable.</summary>
public sealed class ChatFormatStore(IMySqlDb db) : IChatFormatStore
{
    public async Task<ChatFormat?> GetAsync(long userId, CancellationToken ct)
    {
        var token = await db.QuerySingleOrDefaultAsync<string>(
            "SELECT chat_format FROM user_preference WHERE user_id = @userId",
            new { userId },
            readOnly: true,
            ct: ct
        );
        return ChatFormats.TryParse(token, out var format) ? format : null;
    }

    public Task SetAsync(long userId, ChatFormat format, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            INSERT INTO user_preference (user_id, theme, chat_format, updated_utc) VALUES (@userId, @theme, @format, UTC_TIMESTAMP())
            ON DUPLICATE KEY UPDATE chat_format = VALUES(chat_format), updated_utc = VALUES(updated_utc)
            """,
            new
            {
                userId,
                theme = ThemeIds.ToAttr(ThemeId.Auto),
                format = ChatFormats.Token(format),
            },
            ct
        );
}
