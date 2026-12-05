using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The old Kingdom Command look is gone: no <c>--ks-</c> token, no <c>kc-</c> class, none of its fonts (Cinzel, Reem Kufi,
/// Readex Pro) and none of its gold hex values anywhere the site is served from (wwwroot), written (views), built (C#, csproj)
/// or documented (docs outside docs/superpowers, which is history, and scripts/).
/// </summary>
public class NoOldIdentityTests
{
    private static readonly Regex Old = new(
        @"--ks-|(?<![\w-])kc\d?-|Cinzel|Reem\s?Kufi|ReemKufi|Readex|#(?:E2B95B|F3D58C|C9A24A|8A6420|C66A22|7E3F10|1A1610|2A1F12)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    /// <summary>Old camelCase names in script and code (kcGuarded, kcSubmitted). Case-sensitive on purpose: the resource key prefixes KcEv. and Kc7. are kept.</summary>
    private static readonly Regex OldNames = new(@"(?<![\w-])kc[A-Z]\w*", RegexOptions.Compiled);

    private static readonly string[] TextExtensions =
    [
        ".css",
        ".js",
        ".svg",
        ".json",
        ".txt",
        ".html",
        ".webmanifest",
        ".cshtml",
        ".cs",
        ".csproj",
        ".md",
        ".ps1",
        ".cjs",
        ".sh",
    ];

    private static readonly string[] CodeExtensions = [".js", ".cs", ".cshtml"];

    private static string Rel(string path) => Path.GetRelativePath(RepoPaths.RepoRoot(), path).Replace(Path.DirectorySeparatorChar, '/');

    private static bool IsBuildOutput(string rel) =>
        rel.Contains("/bin/") || rel.Contains("/obj/") || rel.StartsWith("docs/superpowers/") || rel.Contains("/node_modules/");

    private static IEnumerable<string> Files(string root) =>
        Directory
            .EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => TextExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !IsBuildOutput(Rel(f)));

    private static List<(string Area, string Hit)> Scan()
    {
        var repo = RepoPaths.RepoRoot();
        var app = RepoPaths.AppRoot();
        var files = Files(app)
            .Concat(Directory.EnumerateFiles(repo, "*.csproj", SearchOption.AllDirectories).Where(f => !IsBuildOutput(Rel(f))))
            .Concat(Files(Path.Combine(repo, "docs")))
            .Concat(Files(Path.Combine(repo, "scripts")))
            .Distinct();
        var hits = new List<(string, string)>();
        foreach (var f in files)
        {
            var rel = Rel(f);
            var area =
                rel.StartsWith("Kingshot-Utils/wwwroot/") ? "wwwroot"
                : rel.StartsWith("Kingshot-Utils/") ? "app"
                : "repo";
            var lines = File.ReadAllLines(f);
            for (var i = 0; i < lines.Length; i++)
                if (Old.IsMatch(lines[i]) || (CodeExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && OldNames.IsMatch(lines[i])))
                    hits.Add((area, $"{rel}:{i + 1}: {lines[i].Trim()}"));
        }
        return hits;
    }

    // Computed once: the scan reads every source file.
    private static readonly Lazy<List<(string Area, string Hit)>> AllHits = new(Scan);

    private static string Report(string area) => string.Join("\n", AllHits.Value.Where(h => h.Area == area).Select(h => h.Hit).Take(60));

    [Fact]
    public void No_old_identity_left_in_wwwroot() => Assert.True(Report("wwwroot").Length == 0, "wwwroot:\n" + Report("wwwroot"));

    [Fact]
    public void No_old_identity_left_in_views_and_csharp() => Assert.True(Report("app").Length == 0, "views and C#:\n" + Report("app"));

    [Fact]
    public void No_old_identity_left_in_csproj_docs_and_scripts() =>
        Assert.True(Report("repo").Length == 0, "csproj, docs, scripts:\n" + Report("repo"));
}
