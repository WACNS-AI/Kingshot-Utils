using System.Globalization;
using System.Text;
using Kingshot_Utils.Features.Input;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>A validated target: the kind, its stored key and the parts the key is made of.</summary>
public sealed record TargetRef(TargetKind Kind, string Key, string? GovernorId, int? Kid, string? Tag);

/// <summary>Validation and clean-up of what a visitor posts: ids, notes and group names. Pure, so the rules are testable without a site.</summary>
public static class TargetKeys
{
    public const int GroupNameMaxLength = 40;

    /// <summary>The database value of the kind (the <c>user_targets.kind</c> enum).</summary>
    public static string ToDb(TargetKind kind) =>
        kind switch
        {
            TargetKind.Player => "player",
            TargetKind.Alliance => "alliance",
            _ => "kingdom",
        };

    public static TargetKind? ParseKind(string? text) =>
        text?.Trim().ToLowerInvariant() switch
        {
            "player" or "players" => TargetKind.Player,
            "alliance" or "alliances" => TargetKind.Alliance,
            "kingdom" or "kingdoms" => TargetKind.Kingdom,
            _ => null,
        };

    /// <summary>The key as it is stored (digits only; "kid/TAG"; a kingdom number), or null when it is not valid for the kind.</summary>
    public static TargetRef? Normalise(TargetKind kind, string? key)
    {
        var text = (key ?? "").Trim();
        switch (kind)
        {
            case TargetKind.Player:
                return IdParsing.TryParseGovernorId(text, out var gid) ? new TargetRef(kind, gid, gid, null, null) : null;
            case TargetKind.Kingdom:
                return IdParsing.TryParseKingdomId(text, out var kid) ? new TargetRef(kind, kid.ToString(CultureInfo.InvariantCulture), null, kid, null) : null;
            default:
                var parts = text.Split('/', 2);
                return parts.Length == 2 && IdParsing.TryParseKingdomId(parts[0], out var ak) && IdParsing.TryParseAllianceTag(parts[1], out var tag)
                    ? new TargetRef(kind, ak.ToString(CultureInfo.InvariantCulture) + "/" + tag, null, ak, tag)
                    : null;
        }
    }

    /// <summary>The note trimmed, with control characters (new lines included) turned into spaces and runs of spaces folded, cut to <paramref name="maxChars"/>. Null when nothing is left or notes are off (0).</summary>
    public static string? CleanNote(string? note, int maxChars) => Clean(note, maxChars);

    /// <summary>The group name, cleaned the same way and cut to <see cref="GroupNameMaxLength"/>; null when empty.</summary>
    public static string? CleanGroupName(string? name) => Clean(name, GroupNameMaxLength);

    private static string? Clean(string? text, int max)
    {
        if (max <= 0 || string.IsNullOrWhiteSpace(text))
            return null;
        var sb = new StringBuilder(Math.Min(text.Length, max));
        var space = true;
        foreach (var ch in text)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!space)
                    sb.Append(' ');
                space = true;
                continue;
            }

            sb.Append(ch);
            space = false;
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned.Length > max)
        {
            // Never cut a surrogate pair in half.
            var cut = max;
            if (char.IsHighSurrogate(cleaned[cut - 1]))
                cut--;
            cleaned = cleaned[..cut].TrimEnd();
        }

        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>The first <paramref name="chars"/> characters of a note and whether it was cut (the table shows the start; the rest opens on tap).</summary>
    public static (string Text, bool Cut) Preview(string note, int chars)
    {
        if (chars <= 0 || note.Length <= chars)
            return (note, false);
        var cut = char.IsHighSurrogate(note[chars - 1]) ? chars - 1 : chars;
        return (note[..cut].TrimEnd(), true);
    }
}
