using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The old Kingdom Command look is gone: no <c>--ks-</c> token, no <c>kc-</c> class, none of its fonts (Cinzel, Reem Kufi,
/// Readex Pro) and none of its gold hex values anywhere the site is served from (wwwroot), written (views) or built (C#).
/// </summary>
public class NoOldIdentityTests
{
    private static readonly Regex Old = new(
        @"--ks-|(?<![\w-])kc\d?-|Cinzel|Reem\s?Kufi|ReemKufi|Readex|#(?:E2B95B|F3D58C|C9A24A|8A6420|C66A22|7E3F10|1A1610|2A1F12)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    private static readonly string[] TextExtensions = [".css", ".js", ".svg", ".json", ".txt", ".html", ".webmanifest", ".cshtml", ".cs"];

    private static IEnumerable<string> Files(string root) =>
        Directory
            .EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => TextExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f =>
            {
                var rel = Path.GetRelativePath(RepoPaths.AppRoot(), f).Replace(Path.DirectorySeparatorChar, '/');
                return !rel.StartsWith("bin/") && !rel.StartsWith("obj/");
            });

    private static List<string> Hits(string root) =>
        Files(root)
            .SelectMany(f =>
                File.ReadAllLines(f)
                    .Select((line, i) => (line, i))
                    .Where(x => Old.IsMatch(x.line))
                    .Select(x => $"{Path.GetRelativePath(RepoPaths.AppRoot(), f).Replace(Path.DirectorySeparatorChar, '/')}:{x.i + 1}: {x.line.Trim()}")
            )
            .ToList();

    [Fact]
    public void No_old_identity_left_in_wwwroot() =>
        Assert.True(Hits(Path.Combine(RepoPaths.AppRoot(), "wwwroot")) is { Count: 0 } w, "wwwroot:\n" + string.Join("\n", Hits(Path.Combine(RepoPaths.AppRoot(), "wwwroot")).Take(40)));

    [Fact]
    public void No_old_identity_left_in_views_and_csharp()
    {
        var app = RepoPaths.AppRoot();
        var hits = Files(app)
            .Where(f => !Path.GetRelativePath(app, f).Replace(Path.DirectorySeparatorChar, '/').StartsWith("wwwroot/"))
            .SelectMany(f =>
                File.ReadAllLines(f)
                    .Select((line, i) => (line, i))
                    .Where(x => Old.IsMatch(x.line))
                    .Select(x => $"{Path.GetRelativePath(app, f).Replace(Path.DirectorySeparatorChar, '/')}:{x.i + 1}: {x.line.Trim()}")
            )
            .ToList();
        Assert.True(hits.Count == 0, hits.Count + " hit(s):\n" + string.Join("\n", hits.Take(60)));
    }
}
