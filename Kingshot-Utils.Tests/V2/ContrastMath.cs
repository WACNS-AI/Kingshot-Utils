using System.Globalization;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// WCAG 2.x contrast for the v2 colour tests. Parses <c>#hex</c> (3, 4, 6 or 8 digits), <c>rgb()/rgba()</c> (comma or space
/// syntax, optional alpha) and <c>oklch()</c>. A colour with alpha is composited over <c>groundForAlpha</c> (default: black)
/// before its luminance is taken; the background of a pair is composited over the same ground.
/// </summary>
internal static class ContrastMath
{
    public static double Ratio(string fg, string bg, string? groundForAlpha = null)
    {
        var ground = groundForAlpha is null ? (0d, 0d, 0d) : Flatten(Parse(groundForAlpha), (0d, 0d, 0d));
        var back = Flatten(Parse(bg), ground);
        var front = Flatten(Parse(fg), back);
        var a = Luminance(front);
        var b = Luminance(back);
        var (hi, lo) = a >= b ? (a, b) : (b, a);
        return (hi + 0.05) / (lo + 0.05);
    }

    // sRGB channels 0..1 plus alpha.
    private readonly record struct Rgba(double R, double G, double B, double A);

    private static (double, double, double) Flatten(Rgba c, (double R, double G, double B) over) =>
        (c.R * c.A + over.R * (1 - c.A), c.G * c.A + over.G * (1 - c.A), c.B * c.A + over.B * (1 - c.A));

    private static double Luminance((double R, double G, double B) c) =>
        0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);

    private static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    private static double Gamma(double v) => v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;

    private static Rgba Parse(string css)
    {
        var s = css.Trim();
        if (s.StartsWith('#'))
            return ParseHex(s[1..]);
        var open = s.IndexOf('(');
        if (open < 0 || !s.EndsWith(')'))
            throw new FormatException("Unsupported colour: " + css);
        var fn = s[..open].Trim().ToLowerInvariant();
        var parts = Regex.Split(s[(open + 1)..^1].Trim(), @"\s*[,/]\s*|\s+").Where(p => p.Length > 0).ToArray();
        return fn switch
        {
            "rgb" or "rgba" => new Rgba(Channel(parts[0]), Channel(parts[1]), Channel(parts[2]), parts.Length > 3 ? Alpha(parts[3]) : 1),
            "oklch" => Oklch(Number(parts[0], 1), Number(parts[1], 0.4), Number(parts[2].Replace("deg", "")), parts.Length > 3 ? Alpha(parts[3]) : 1),
            _ => throw new FormatException("Unsupported colour: " + css),
        };
    }

    private static Rgba ParseHex(string h)
    {
        if (h.Length is 3 or 4)
            h = string.Concat(h.Select(c => new string(c, 2)));
        if (h.Length is not (6 or 8))
            throw new FormatException("Bad hex colour: #" + h);
        double B(int i) => int.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
        return new Rgba(B(0), B(2), B(4), h.Length == 8 ? B(6) : 1);
    }

    private static double Number(string p, double percentScale = 1) =>
        p.EndsWith('%') ? double.Parse(p[..^1], CultureInfo.InvariantCulture) / 100 * percentScale : double.Parse(p, CultureInfo.InvariantCulture);

    private static double Channel(string p) =>
        (p.EndsWith('%') ? double.Parse(p[..^1], CultureInfo.InvariantCulture) * 2.55 : double.Parse(p, CultureInfo.InvariantCulture)) / 255d;

    private static double Alpha(string p) => p.EndsWith('%') ? double.Parse(p[..^1], CultureInfo.InvariantCulture) / 100 : double.Parse(p, CultureInfo.InvariantCulture);

    private static Rgba Oklch(double l, double c, double hDeg, double a)
    {
        var h = hDeg * Math.PI / 180;
        var (la, lb) = (c * Math.Cos(h), c * Math.Sin(h));
        var l_ = Math.Pow(l + 0.3963377774 * la + 0.2158037573 * lb, 3);
        var m_ = Math.Pow(l - 0.1055613458 * la - 0.0638541728 * lb, 3);
        var s_ = Math.Pow(l - 0.0894841775 * la - 1.2914855480 * lb, 3);
        double Clamp(double v) => Math.Clamp(Gamma(Math.Clamp(v, 0, 1)), 0, 1);
        return new Rgba(
            Clamp(4.0767416621 * l_ - 3.3077115913 * m_ + 0.2309699292 * s_),
            Clamp(-1.2684380046 * l_ + 2.6097574011 * m_ - 0.3413193965 * s_),
            Clamp(-0.0041960863 * l_ - 0.7034186147 * m_ + 1.7076147010 * s_),
            a
        );
    }
}

public class ContrastMathTests
{
    [Fact]
    public void Black_on_white_is_21() => Assert.Equal(21d, ContrastMath.Ratio("#000000", "#ffffff"), 3);

    [Fact]
    public void Grey_777_on_white_is_about_4_48() => Assert.Equal(4.48, ContrastMath.Ratio("#777", "#fff"), 2);

    [Fact]
    public void Alpha_is_composited_over_the_ground() =>
        // 50% white over black is 127.5 grey, which is 5.28:1 against black.
        Assert.Equal(5.28, ContrastMath.Ratio("rgba(255,255,255,.5)", "#000", "#000"), 2);

    [Fact]
    public void Rgb_space_syntax_and_oklch_parse()
    {
        Assert.Equal(21d, ContrastMath.Ratio("rgb(0 0 0)", "rgb(255 255 255)"), 3);
        Assert.Equal(21d, ContrastMath.Ratio("oklch(0 0 0)", "oklch(1 0 0)"), 1);
    }
}
