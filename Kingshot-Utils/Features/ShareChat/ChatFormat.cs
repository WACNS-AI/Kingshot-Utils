namespace Kingshot_Utils.Features.ShareChat;

/// <summary>The chat apps and plain text that "Copy for chat" writes for. The token (see <see cref="ChatFormats.Token"/>) is what the URL, the setting and the stored preference carry.</summary>
public enum ChatFormat
{
    WhatsApp,
    Telegram,
    Line,
    Kakao,
    Plain,
    Discord,
}

public static class ChatFormats
{
    private static readonly IReadOnlyDictionary<string, ChatFormat> ByToken = new Dictionary<string, ChatFormat>(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["whatsapp"] = ChatFormat.WhatsApp,
        ["telegram"] = ChatFormat.Telegram,
        ["line"] = ChatFormat.Line,
        ["kakao"] = ChatFormat.Kakao,
        ["plain"] = ChatFormat.Plain,
        ["discord"] = ChatFormat.Discord,
    };

    /// <summary>Every token, in the order the sheet shows them: the valid values of <c>share.chat.formats</c>.</summary>
    public static IReadOnlyList<string> AllTokens { get; } = ["whatsapp", "telegram", "line", "kakao", "plain", "discord"];

    public static bool TryParse(string? token, out ChatFormat format)
    {
        format = default;
        return token is not null && ByToken.TryGetValue(token.Trim(), out format);
    }

    public static string Token(ChatFormat format) =>
        format switch
        {
            ChatFormat.WhatsApp => "whatsapp",
            ChatFormat.Telegram => "telegram",
            ChatFormat.Line => "line",
            ChatFormat.Kakao => "kakao",
            ChatFormat.Plain => "plain",
            ChatFormat.Discord => "discord",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
}
