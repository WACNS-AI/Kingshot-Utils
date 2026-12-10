using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>The "Copy for chat" catalog settings (group <c>sharechat</c>): every switch, list and limit of the feature, none hardcoded.</summary>
public static class ChatShareSettings
{
    public const string Group = "sharechat";

    public static readonly SettingKey<bool> Enabled = new("share.chat.enabled");
    public static readonly SettingKey<IReadOnlyList<string>> Formats = new("share.chat.formats");
    public static readonly SettingKey<IReadOnlyList<string>> TimeZones = new("share.chat.time_zones");
    public static readonly SettingKey<int> MaxUrlLength = new("share.chat.max_url_length");
    public static readonly SettingKey<int> PerMinute = new("share.chat.per_minute");
    public static readonly SettingKey<bool> DiscordSuppressEmbed = new("share.chat.discord_suppress_embed");

    private static readonly IReadOnlyDictionary<ChatFormat, SettingKey<int>> MaxLengthKeys = new Dictionary<ChatFormat, SettingKey<int>>
    {
        [ChatFormat.WhatsApp] = new("share.chat.max_length.whatsapp"),
        [ChatFormat.Telegram] = new("share.chat.max_length.telegram"),
        [ChatFormat.Line] = new("share.chat.max_length.line"),
        [ChatFormat.Kakao] = new("share.chat.max_length.kakao"),
        [ChatFormat.Plain] = new("share.chat.max_length.plain"),
        [ChatFormat.Discord] = new("share.chat.max_length.discord"),
    };

    // Discord refuses a message over 2000 characters (without Nitro), so its default is 2000; the others keep the spec's 3500,
    // which is under Telegram's 4096 and LINE's 5000.

    /// <summary>The length limit of one format (<c>share.chat.max_length.&lt;format&gt;</c>).</summary>
    public static SettingKey<int> MaxLength(ChatFormat format) => MaxLengthKeys[format];

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new("share.chat.enabled", SettingType.Bool, true, Group, "Settings.ShareChat.Enabled", "Settings.ShareChat.EnabledHelp"),
        new(
            "share.chat.formats",
            SettingType.TextList,
            ChatFormats.AllTokens.ToArray(),
            Group,
            "Settings.ShareChat.Formats",
            "Settings.ShareChat.FormatsHelp",
            Validate: ValidFormats
        ),
        new(
            "share.chat.time_zones",
            SettingType.TextList,
            new[] { "UTC" },
            Group,
            "Settings.ShareChat.TimeZones",
            "Settings.ShareChat.TimeZonesHelp",
            Validate: ValidZones
        ),
        new(
            "share.chat.max_length.whatsapp",
            SettingType.Int,
            3500,
            Group,
            "Settings.ShareChat.MaxLength.whatsapp",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_length.telegram",
            SettingType.Int,
            3500,
            Group,
            "Settings.ShareChat.MaxLength.telegram",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_length.line",
            SettingType.Int,
            3500,
            Group,
            "Settings.ShareChat.MaxLength.line",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_length.kakao",
            SettingType.Int,
            3500,
            Group,
            "Settings.ShareChat.MaxLength.kakao",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_length.plain",
            SettingType.Int,
            3500,
            Group,
            "Settings.ShareChat.MaxLength.plain",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_length.discord",
            SettingType.Int,
            2000,
            Group,
            "Settings.ShareChat.MaxLength.discord",
            "Settings.ShareChat.MaxLengthHelp",
            Min: 200,
            Max: 20000,
            Unit: "chars"
        ),
        new(
            "share.chat.max_url_length",
            SettingType.Int,
            1800,
            Group,
            "Settings.ShareChat.MaxUrlLength",
            "Settings.ShareChat.MaxUrlLengthHelp",
            Min: 200,
            Max: 8000,
            Unit: "chars"
        ),
        new(
            "share.chat.per_minute",
            SettingType.Int,
            30,
            Group,
            "Settings.ShareChat.PerMinute",
            "Settings.ShareChat.PerMinuteHelp",
            Min: 1,
            Max: 600,
            Unit: "/min"
        ),
        new(
            "share.chat.discord_suppress_embed",
            SettingType.Bool,
            true,
            Group,
            "Settings.ShareChat.DiscordSuppressEmbed",
            "Settings.ShareChat.DiscordSuppressEmbedHelp"
        ),
    ];

    private static string? ValidFormats(object value)
    {
        var tokens = value is IEnumerable<string> list ? list.ToList() : [];
        return tokens.Count > 0 && tokens.All(t => ChatFormats.TryParse(t, out _)) ? null : "Settings.ShareChat.FormatUnknown";
    }

    private static string? ValidZones(object value)
    {
        var zones = value is IEnumerable<string> list ? list.ToList() : [];
        return zones.All(z => ChatTime.TryZone(z, out _)) ? null : "Settings.ShareChat.ZoneUnknown";
    }
}
