using System.Text;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// View-transition names for the shared elements of a page morph. A list row and the hero of its detail page carry the same name,
/// so the browser grows one into the other. Names are made of <c>[a-z0-9-]</c> only (a CSS identifier that is always valid) and
/// are mirrored by wwwroot/js/k/transitions.js, which names the clicked row's avatar and name: keep the two in step.
/// </summary>
public static class VtNames
{
    /// <summary>The avatar's suffix.</summary>
    public const string AvatarSuffix = "-a";

    /// <summary>The name's suffix.</summary>
    public const string NameSuffix = "-n";

    /// <summary>The hero name for one thing, e.g. <c>k-hero-player-7</c>; add <see cref="AvatarSuffix"/> or <see cref="NameSuffix"/> for its parts.</summary>
    public static string Hero(string kind, string id) => "k-hero-" + Clean(kind) + "-" + Clean(id);

    /// <summary>
    /// Lower-case letters, digits and hyphens stay; upper case is lowered; any other character becomes <c>-x</c>, its code in hex
    /// and a closing hyphen, so stripped characters never merge two ids. Not strictly injective: case is folded, and an id that spells
    /// out such an escape itself ("a-x20-b") matches the id it escapes ("a b"); a kind contains no hyphen (the script splits a key at its first one).
    /// </summary>
    public static string Clean(string? text)
    {
        var sb = new StringBuilder();
        foreach (var rune in (text ?? "").Trim().EnumerateRunes())
        {
            var v = rune.Value;
            if (v is >= 'A' and <= 'Z')
                v += 32;
            if (v is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                sb.Append((char)v);
            else
                sb.Append("-x").Append(v.ToString("x")).Append('-');
        }
        return sb.ToString();
    }
}
