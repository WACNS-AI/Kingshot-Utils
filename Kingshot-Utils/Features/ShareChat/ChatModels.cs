namespace Kingshot_Utils.Features.ShareChat;

public enum ChatBlockKind
{
    /// <summary>Plain lines.</summary>
    Text,

    /// <summary>Each line is an item with the format's list marker.</summary>
    List,

    /// <summary>Lines the reader selects and copies (codes). WhatsApp puts them in a monospace block.</summary>
    Code,

    /// <summary>One time, with <see cref="ChatBlock.AtUtc"/>; the formatter writes it in UTC and in each zone of the context.</summary>
    TimeLine,
}

/// <summary>One part of a message. <see cref="Heading"/> titles the block; <see cref="Lines"/> are plain text and the formatter adds the markup.</summary>
public sealed record ChatBlock(ChatBlockKind Kind, string? Heading, IReadOnlyList<string> Lines)
{
    /// <summary>The instant of a <see cref="ChatBlockKind.TimeLine"/> block (UTC).</summary>
    public DateTime? AtUtc { get; init; }
}

/// <summary>A message before it is formatted. <see cref="Url"/> is the canonical link the message ends with.</summary>
public sealed record ChatDoc(string Title, IReadOnlyList<ChatBlock> Blocks, string Url);

/// <summary>What a source and the formatter know about the reader: the culture (right-to-left marks), the zones for time lines (the sender's zone is already added), the site name and the site's absolute base address.</summary>
public sealed record ChatContext(string CultureName, IReadOnlyList<string> TimeZoneIds, string SiteName, string BaseUrl);

/// <summary>The formatter's limits and texts, all read from settings or resources by the service: nothing here is a default.</summary>
public sealed record ChatFormatOptions(int MaxLength, bool DiscordSuppressEmbed, string MoreTemplate);

/// <summary>The kind and key a "Copy for chat" button copies.</summary>
public sealed record ChatShareRef(string Kind, string Key);

/// <summary>The text the endpoint returns (JSON <c>{text, length}</c>).</summary>
public sealed record ChatShareText(string Text, int Length);
