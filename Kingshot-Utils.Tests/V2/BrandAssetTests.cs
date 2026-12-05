using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 crest and brand assets under wwwroot/img/k (rasterised by scripts/brand/render.ps1).</summary>
public class BrandAssetTests
{
    private static string KDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "img", "k");

    private static (int W, int H) PngSize(string file)
    {
        var b = File.ReadAllBytes(Path.Combine(KDir, file));
        Assert.True(b.Length > 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G', $"{file} is not a PNG");
        return (BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20, 4)));
    }

    [Theory]
    [InlineData("mark.svg")]
    [InlineData("mark-on-dark.svg")]
    [InlineData("favicon.svg")]
    public void Svgs_have_viewbox_and_title_and_no_script(string file)
    {
        var svg = File.ReadAllText(Path.Combine(KDir, file));
        Assert.Matches(@"<svg[^>]*\sviewBox=""[^""]+""", svg);
        Assert.Matches(@"<title[^>]*>[^<]+</title>", svg);
        Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
        Assert.False(Regex.IsMatch(svg, @"\son\w+\s*=", RegexOptions.IgnoreCase), "no event handler attributes");
        Assert.DoesNotContain("sodipodi", svg);
        Assert.DoesNotContain("inkscape", svg);
    }

    [Theory]
    [InlineData("icon-192.png", 192, 192)]
    [InlineData("icon-512.png", 512, 512)]
    [InlineData("apple-touch-icon.png", 180, 180)]
    [InlineData("og-default.png", 1200, 630)]
    public void Pngs_have_the_named_sizes(string file, int w, int h) => Assert.Equal((w, h), PngSize(file));

    [Fact]
    public void Og_default_is_under_300_KB() =>
        Assert.True(new FileInfo(Path.Combine(KDir, "og-default.png")).Length < 300 * 1024);

    [Fact]
    public void Favicon_ico_holds_16_32_and_48()
    {
        var b = File.ReadAllBytes(Path.Combine(KDir, "favicon.ico"));
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(2, 2)));
        var count = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(4, 2));
        var sizes = Enumerable.Range(0, count).Select(i => (int)b[6 + i * 16]).Order().ToArray();
        Assert.Equal([16, 32, 48], sizes);
    }
}
