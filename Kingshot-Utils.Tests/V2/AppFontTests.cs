using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// The v2 fonts: every @font-face in app.css points at a real woff2 (hashed like asp-append-version), swaps, ships its OFL text,
/// and the files app.css references stay inside the budget the old TTF set (278,544 bytes). The old site's fonts are not counted.
/// </summary>
public class AppFontTests
{
    private const long Budget = 278_544;

    private static string Root => Features.SiteCssTests.RepoRoot();

    private static string CssDir => Path.Combine(Root, "Kingshot-Utils", "wwwroot", "css");

    private static string FontsDir => Path.Combine(Root, "Kingshot-Utils", "wwwroot", "fonts");

    private static string AppCss => File.ReadAllText(Path.Combine(CssDir, "app.css")).Replace("\r\n", "\n");

    private static readonly Regex FaceSrc = new(@"src:\s*url\(""?([^"")]+)""?\)", RegexOptions.Compiled);

    // The font files app.css references, as the url written in the stylesheet (relative to wwwroot/css).
    private static List<string> Urls() => FaceSrc.Matches(AppCss).Select(m => m.Groups[1].Value).ToList();

    private static string PathOf(string url) => Path.GetFullPath(Path.Combine(CssDir, url.Split('?', 2)[0]));

    [Fact]
    public void Every_face_file_exists_and_is_woff2()
    {
        var urls = Urls();
        Assert.True(urls.Count >= 3, "app.css should declare Inter, Noto Sans Arabic and JetBrains Mono");
        foreach (var url in urls)
        {
            Assert.EndsWith(".woff2", url.Split('?', 2)[0]);
            var path = PathOf(url);
            Assert.True(File.Exists(path), "font-face src missing: " + url);
            Assert.Equal("wOF2", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path).Take(4).ToArray()));
        }

        var families = Regex.Matches(AppCss, @"@font-face\s*\{[^}]*font-family:\s*""([^""]+)""").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Superset(new HashSet<string> { "Inter", "Noto Sans Arabic", "JetBrains Mono" }, families);
    }

    [Fact]
    public void Face_urls_carry_the_current_file_hash()
    {
        // The same SHA-256 base64url that asp-append-version writes, so a preload of the page's URL is the one the CSS reuses.
        foreach (var url in Urls())
        {
            var digest = SHA256.HashData(File.ReadAllBytes(PathOf(url)));
            var hash = Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            Assert.EndsWith("?v=" + hash, url);
        }
    }

    [Fact]
    public void All_font_files_fit_the_budget()
    {
        var total = Urls().Select(PathOf).Distinct().Sum(f => new FileInfo(f).Length);
        Assert.True(total <= Budget, $"app.css fonts total {total} bytes, over the {Budget}-byte budget");
    }

    [Fact]
    public void Faces_use_swap()
    {
        var faces = Regex.Matches(AppCss, @"@font-face\s*\{([^}]*)\}").Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(faces);
        Assert.All(faces, body => Assert.Contains("font-display: swap", body));
    }

    [Fact]
    public void Ofl_text_ships_with_each_font()
    {
        foreach (var url in Urls())
        {
            var woff2 = PathOf(url);
            var licence = Path.Combine(FontsDir, Path.GetFileName(woff2).Replace("-Variable.woff2", "-OFL.txt"));
            Assert.True(File.Exists(licence), "licence missing beside " + Path.GetFileName(woff2));
            Assert.Contains("SIL OPEN FONT LICENSE Version 1.1", File.ReadAllText(licence));
        }
    }

    [Fact]
    public void Font_tokens_put_Noto_first_for_Arabic()
    {
        var css = Regex.Replace(AppCss, @"/\*.*?\*/", "", RegexOptions.Singleline);
        foreach (var token in new[] { "--k-font-text:", "--k-font-display:", "--k-font-mono:" })
            Assert.Contains(token, css);
        Assert.Matches(@":lang\(ar\)\s*\{[^}]*--k-font-text:\s*""Noto Sans Arabic""", css);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Preloads_are_at_most_two_and_exist(bool rtl, int expected)
    {
        var paths = V2Fonts.Preloads(rtl);
        Assert.InRange(paths.Count, 1, 2);
        Assert.Equal(expected, paths.Count);
        Assert.Contains("/fonts/Inter-Variable.woff2", paths);
        Assert.Equal(rtl, paths.Contains("/fonts/NotoSansArabic-Variable.woff2"));
        foreach (var path in paths)
        {
            Assert.StartsWith("/fonts/", path);
            Assert.True(File.Exists(Path.Combine(Root, "Kingshot-Utils", "wwwroot", path.TrimStart('/'))), path);
        }
    }
}
