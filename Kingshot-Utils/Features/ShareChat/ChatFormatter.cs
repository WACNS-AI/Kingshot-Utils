using System.Globalization;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>
/// The markup one chat app uses. The rest of a message (title, blocks, footer, truncation) is the same for every format.
/// </summary>
public sealed record ChatFormatRule(
    string BoldOpen,
    string BoldClose,
    string ItalicOpen,
    string ItalicClose,
    string ListMarker,
    string Divider,
    bool CodeFence,
    bool DiscordTimes,
    bool AngleLinksWhenSuppressed,
    bool EscapeMentions = false
);

/// <summary>
/// Writes a <see cref="ChatDoc"/> for one chat app. Table-driven: the markup lives in <see cref="Rules"/>.
/// </summary>
public static class ChatFormatter
{
    private const string RightToLeftMark = "‏";
    private const string Fence = "```";
    private const string ZeroWidthSpace = "\u200B";
    private const int LineDividerLength = 24;

    /// <summary>
    /// LINE shows markdown characters raw, so it gets none. WhatsApp is the only one with code fences (codes are easy to select there).
    /// Discord times are <c>&lt;t:UNIX:F&gt;</c> tags, which each reader sees in their own zone.
    /// </summary>
    private static readonly IReadOnlyDictionary<ChatFormat, ChatFormatRule> Rules = new Dictionary<ChatFormat, ChatFormatRule>
    {
        [ChatFormat.WhatsApp] = new("*", "*", "_", "_", "• ", "", CodeFence: true, DiscordTimes: false, AngleLinksWhenSuppressed: false),
        // Telegram turns **bold**, __italic__ and ``` blocks into formatting when the pasted text is sent; a code in a block is copied with one tap.
        [ChatFormat.Telegram] = new("**", "**", "__", "__", "• ", "", CodeFence: true, DiscordTimes: false, AngleLinksWhenSuppressed: false),
        [ChatFormat.Line] = new(
            "",
            "",
            "",
            "",
            "・",
            new string('—', LineDividerLength),
            CodeFence: false,
            DiscordTimes: false,
            AngleLinksWhenSuppressed: false
        ),
        [ChatFormat.Kakao] = new("", "", "", "", "- ", "", CodeFence: false, DiscordTimes: false, AngleLinksWhenSuppressed: false),
        [ChatFormat.Plain] = new("", "", "", "", "- ", "", CodeFence: false, DiscordTimes: false, AngleLinksWhenSuppressed: false),
        [ChatFormat.Discord] = new(
            "**",
            "**",
            "*",
            "*",
            "- ",
            "",
            CodeFence: false,
            DiscordTimes: true,
            AngleLinksWhenSuppressed: true,
            EscapeMentions: true
        ),
    };

    /// <summary>Cultures written right to left: their lines start with a right-to-left mark, so the chat app shows them in order.</summary>
    private static readonly HashSet<string> RightToLeft = new(StringComparer.OrdinalIgnoreCase) { "ar", "he", "fa", "ur" };

    /// <summary>The message in one format: a title (with a divider under it for LINE), the blocks, then the site name and the canonical link.</summary>
    public static string Render(ChatDoc doc, ChatFormat format, ChatContext context, ChatFormatOptions options)
    {
        var rule = Rules[format];
        var rtl = RightToLeft.Contains(context.CultureName.Split('-')[0]);

        var sections = new List<List<string>>();
        var title = new List<string> { Mark(Bold(rule, Safe(rule, doc.Title)), rtl) };
        if (rule.Divider.Length > 0)
            title.Add(rule.Divider);
        sections.Add(title);

        foreach (var block in doc.Blocks)
        {
            var blockLines = BlockLines(block, rule, context, rtl);
            if (blockLines.Count > 0)
                sections.Add(blockLines);
        }

        sections.Add([Mark(Italic(rule, context.SiteName), rtl), Link(rule, doc.Url, options)]);

        var lines = new List<string>();
        foreach (var section in sections)
        {
            if (lines.Count > 0)
                lines.Add(string.Empty);
            lines.AddRange(section);
        }

        var footerLines = sections[^1].Count;
        var footerStart = lines.Count - footerLines;
        var text = string.Join("\n", lines);
        return text.Length <= options.MaxLength ? text : Truncate(lines, footerStart, doc.Url, options, rtl);
    }

    private static List<string> BlockLines(ChatBlock block, ChatFormatRule rule, ChatContext context, bool rtl)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(block.Heading))
            lines.Add(Mark(Bold(rule, Safe(rule, block.Heading)), rtl));

        switch (block.Kind)
        {
            case ChatBlockKind.Text:
                lines.AddRange(block.Lines.Select(line => Mark(Safe(rule, line), rtl)));
                break;
            case ChatBlockKind.List:
                lines.AddRange(block.Lines.Select(line => Mark(rule.ListMarker + Safe(rule, line), rtl)));
                break;
            case ChatBlockKind.Code:
                // Codes are never marked: a right-to-left mark would be copied together with the code.
                if (rule.CodeFence)
                {
                    lines.Add(Fence);
                    lines.AddRange(block.Lines);
                    lines.Add(Fence);
                }
                else
                {
                    lines.AddRange(block.Lines.Select(line => Safe(rule, line)));
                }
                break;
            case ChatBlockKind.TimeLine:
                if (block.AtUtc is { } at)
                    lines.Add(Mark(TimeText(rule, at, context), rtl));
                break;
        }

        return lines;
    }

    /// <summary>
    /// Keeps the longest run of whole lines that, with "… and n more, see url" and the site name after them, fits the limit.
    /// The note counts the non-empty body lines it leaves out (fence lines are not counted).
    /// </summary>
    private static string Truncate(IReadOnlyList<string> lines, int footerStart, string url, ChatFormatOptions options, bool rtl)
    {
        // The site name stays the last line of every cut message, as the spec asks; the note carries the link.
        var siteLine = lines[footerStart];
        for (var keep = footerStart; keep >= 0; keep--)
        {
            var kept = lines.Take(keep).ToList();
            while (kept.Count > 0 && kept[^1].Length == 0)
                kept.RemoveAt(kept.Count - 1);

            // A cut inside a WhatsApp code block leaves the fence open: close it, so the note below is not code.
            if (kept.Count(line => line == Fence) % 2 == 1)
                kept.Add(Fence);

            // Fence lines are markup, not items: only the lines the reader loses are counted.
            var omitted = lines.Skip(keep).Take(footerStart - keep).Count(line => line.Length > 0 && line != Fence);
            var note = Mark(string.Format(CultureInfo.InvariantCulture, options.MoreTemplate, omitted, url), rtl);
            var body = kept.Count == 0 ? note : string.Join("\n", kept) + "\n\n" + note;
            var candidate = body + "\n" + siteLine;
            if (candidate.Length <= options.MaxLength)
                return candidate;
        }

        // Even the suffix alone is over the limit (a configured limit smaller than the suffix): cut it, rather than send nothing.
        var only = Mark(string.Format(CultureInfo.InvariantCulture, options.MoreTemplate, 0, url), rtl);
        return only[..Math.Min(only.Length, options.MaxLength)];
    }

    /// <summary>
    /// Discord: text that came from players (nicknames, titles) must not ping anyone when pasted, so every <c>@</c> gets a zero-width
    /// space after it (<c>@everyone</c>, <c>@here</c>, <c>&lt;@id&gt;</c> and <c>&lt;@&amp;role&gt;</c> then stay plain text).
    /// </summary>
    private static string Safe(ChatFormatRule rule, string text) =>
        rule.EscapeMentions ? text.Replace("@", "@" + ZeroWidthSpace, StringComparison.Ordinal) : text;

    private static string Bold(ChatFormatRule rule, string text) => rule.BoldOpen + text + rule.BoldClose;

    private static string Italic(ChatFormatRule rule, string text) => rule.ItalicOpen + text + rule.ItalicClose;

    private static string Mark(string line, bool rtl) => rtl ? RightToLeftMark + line : line;

    private static string TimeText(ChatFormatRule rule, DateTime at, ChatContext context) =>
        rule.DiscordTimes ? $"<t:{ChatTime.Unix(at)}:F>" : ChatTime.Line(at, context.TimeZoneIds);

    private static string Link(ChatFormatRule rule, string url, ChatFormatOptions options) =>
        rule.AngleLinksWhenSuppressed && options.DiscordSuppressEmbed ? $"<{url}>" : url;
}
