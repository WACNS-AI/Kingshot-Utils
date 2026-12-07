namespace Kingshot_Utils.Features.Changelog;

/// <summary>One block of an entry's body: a paragraph, or a list of bullets.</summary>
public sealed record ChangelogBlock(bool IsList, IReadOnlyList<string> Lines);

/// <summary>
/// Entry text is plain: a blank line starts a new paragraph, lines starting <c>- </c> are bullets, everything else is text. Nothing is HTML
/// (the view encodes every line) and nothing is turned into a link.
/// </summary>
public static class ChangelogText
{
    public static IReadOnlyList<ChangelogBlock> Blocks(string? body)
    {
        var blocks = new List<ChangelogBlock>();
        if (string.IsNullOrWhiteSpace(body))
            return blocks;

        var paragraph = new List<string>();
        var bullets = new List<string>();

        void Flush()
        {
            if (paragraph.Count > 0)
                blocks.Add(new ChangelogBlock(false, [string.Join(' ', paragraph)]));
            if (bullets.Count > 0)
                blocks.Add(new ChangelogBlock(true, bullets.ToList()));
            paragraph.Clear();
            bullets.Clear();
        }

        foreach (var raw in body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                Flush();
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                // A bullet after loose text starts a list; text after bullets starts a paragraph.
                if (paragraph.Count > 0)
                    Flush();
                bullets.Add(line[2..].Trim());
            }
            else
            {
                if (bullets.Count > 0)
                    Flush();
                paragraph.Add(line);
            }
        }

        Flush();
        return blocks;
    }
}
