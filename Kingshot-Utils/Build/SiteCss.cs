// Builds the stylesheets from wwwroot/css/src. Not part of the app (the csproj removes Build/** from Compile). Compiled twice: by MSBuild (RoslynCodeTaskFactory, see
// Kingshot-Utils.csproj) as the BuildSiteCss task, and by the test project (with SITE_CSS_NO_TASK) so the tests check
// the committed files against the same code that wrote them.
using System;
using System.IO;
using System.Linq;
using System.Text;

public static class SiteCss
{
    public const string Header =
        "/* GENERATED FILE: do not edit. Built from wwwroot/css/src (file order in _order.txt): edit the sources, then build. */\n\n";

    /// <summary>The readable stylesheet: the header, then every source in _order.txt order, with LF line ends.</summary>
    public static string Concat(string sourceDir)
    {
        var sb = new StringBuilder(Header);
        foreach (var name in File.ReadAllLines(Path.Combine(sourceDir, "_order.txt")).Select(l => l.Trim()).Where(l => l.Length > 0))
            sb.Append(File.ReadAllText(Path.Combine(sourceDir, name)).Replace("\r\n", "\n"));
        return sb.ToString();
    }

    /// <summary>The same readable stylesheet from a folder: every *.css in it, in ordinal file-name order (no order file), same header, LF.</summary>
    public static string ConcatFolder(string dir)
    {
        var sb = new StringBuilder(Header);
        foreach (var file in Directory.GetFiles(dir, "*.css").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
            sb.Append(File.ReadAllText(file).Replace("\r\n", "\n"));
        return sb.ToString();
    }

    /// <summary>
    /// The served stylesheet: <paramref name="css"/> without comments and without the whitespace CSS does not need.
    /// Conservative on purpose: text inside strings is copied as is, a run of whitespace becomes one space, and a space is
    /// dropped only next to <c>{ } ; ,</c> and after <c>:</c>, where it can never change meaning (a space before <c>:</c>
    /// is a descendant combinator, and spaces round <c>+ - * /</c> matter inside calc(), so both stay).
    /// </summary>
    public static string Minify(string css)
    {
        var sb = new StringBuilder(css.Length);
        var pendingSpace = false;
        for (var i = 0; i < css.Length; i++)
        {
            var c = css[i];
            if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                    throw new FormatException("Unclosed comment at offset " + i);
                i = end + 1;
                pendingSpace = true;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }
            if (pendingSpace)
            {
                pendingSpace = false;
                var prev = sb.Length > 0 ? sb[sb.Length - 1] : '{';
                if (!IsTight(prev, after: true) && !IsTight(c, after: false))
                    sb.Append(' ');
            }
            if (c == '"' || c == '\'')
            {
                var start = i;
                for (i++; i < css.Length && css[i] != c; i++)
                    if (css[i] == '\\')
                        i++;
                if (i >= css.Length)
                    throw new FormatException("Unclosed string at offset " + start);
                sb.Append(css, start, i - start + 1);
                continue;
            }
            if (c == '}' && sb.Length > 0 && sb[sb.Length - 1] == ';')
                sb.Length--;
            sb.Append(c);
        }
        return sb.ToString();
    }

    // A space next to these is never needed. ':' only counts when it comes before the space ("color: red").
    private static bool IsTight(char c, bool after) => c is '{' or '}' or ';' or ',' || (after && c == ':');
}

#if !SITE_CSS_NO_TASK
public class BuildSiteCss : Microsoft.Build.Utilities.Task
{
    [Microsoft.Build.Framework.Required]
    public string SourceDir { get; set; }

    [Microsoft.Build.Framework.Required]
    public string OutputFile { get; set; }

    [Microsoft.Build.Framework.Required]
    public string MinifiedFile { get; set; }

    /// <summary>True when SourceDir is a folder of NN-*.css files built with ConcatFolder instead of an _order.txt list.</summary>
    public bool FromFolder { get; set; }

    public override bool Execute()
    {
        var text = FromFolder ? SiteCss.ConcatFolder(SourceDir) : SiteCss.Concat(SourceDir);
        WriteIfChanged(OutputFile, text);
        WriteIfChanged(MinifiedFile, SiteCss.Minify(text));
        return true;
    }

    // Only when the text differs, and always LF without a BOM, so a rebuild never churns the file or its fingerprint.
    private static void WriteIfChanged(string path, string text)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != text)
            File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
#endif
