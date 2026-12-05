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
    /// <param name="gamutMap">
    /// How an <c>oklch()</c> colour outside sRGB is shown: false clips each channel (what an old or simple renderer does), true
    /// follows the CSS Color 4 gamut-mapping algorithm (reduce chroma in OKLCH until the clipped colour is within a just
    /// noticeable difference), which is what current browsers do on an sRGB display.
    /// </param>
    public static double Ratio(string fg, string bg, string? groundForAlpha = null, bool gamutMap = false)
    {
        _gamutMap = gamutMap;
        var ground = groundForAlpha is null ? (0d, 0d, 0d) : Flatten(Parse(groundForAlpha), (0d, 0d, 0d));
        var back = Flatten(Parse(bg), ground);
        var front = Flatten(Parse(fg), back);
        var a = Luminance(front);
        var b = Luminance(back);
        var (hi, lo) = a >= b ? (a, b) : (b, a);
        return (hi + 0.05) / (lo + 0.05);
    }

    // Set per call by Ratio; each test thread has its own copy.
    [ThreadStatic]
    private static bool _gamutMap;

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

    private static (double R, double G, double B) OklchToLinear(double l, double c, double hDeg)
    {
        var h = hDeg * Math.PI / 180;
        var (la, lb) = (c * Math.Cos(h), c * Math.Sin(h));
        var l_ = Math.Pow(l + 0.3963377774 * la + 0.2158037573 * lb, 3);
        var m_ = Math.Pow(l - 0.1055613458 * la - 0.0638541728 * lb, 3);
        var s_ = Math.Pow(l - 0.0894841775 * la - 1.2914855480 * lb, 3);
        return (
            4.0767416621 * l_ - 3.3077115913 * m_ + 0.2309699292 * s_,
            -1.2684380046 * l_ + 2.6097574011 * m_ - 0.3413193965 * s_,
            -0.0041960863 * l_ - 0.7034186147 * m_ + 1.7076147010 * s_
        );
    }

    private static (double L, double A, double B) LinearToOklab((double R, double G, double B) c)
    {
        var l = Math.Cbrt(0.4122214708 * c.R + 0.5363325363 * c.G + 0.0514459929 * c.B);
        var m = Math.Cbrt(0.2119034982 * c.R + 0.6806995451 * c.G + 0.1073969566 * c.B);
        var s = Math.Cbrt(0.0883024619 * c.R + 0.2817188376 * c.G + 0.6299787005 * c.B);
        return (
            0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
        );
    }

    private static bool InGamut((double R, double G, double B) c) =>
        c.R is >= -1e-6 and <= 1 + 1e-6 && c.G is >= -1e-6 and <= 1 + 1e-6 && c.B is >= -1e-6 and <= 1 + 1e-6;

    private static (double R, double G, double B) ClipLinear((double R, double G, double B) c) =>
        (Math.Clamp(c.R, 0, 1), Math.Clamp(c.G, 0, 1), Math.Clamp(c.B, 0, 1));

    private static double DeltaEOk((double L, double A, double B) x, (double L, double A, double B) y) =>
        Math.Sqrt(Math.Pow(x.L - y.L, 2) + Math.Pow(x.A - y.A, 2) + Math.Pow(x.B - y.B, 2));

    /// <summary>CSS Color 4 "gamut mapping in OKLCH" (binary search on chroma, local clip, JND 0.02, epsilon 0.0001).</summary>
    private static (double R, double G, double B) GamutMapLinear(double l, double c, double h)
    {
        const double jnd = 0.02;
        const double epsilon = 0.0001;
        if (l >= 1)
            return (1, 1, 1);
        if (l <= 0)
            return (0, 0, 0);
        var origin = OklchToLinear(l, c, h);
        if (InGamut(origin))
            return origin;
        var clipped = ClipLinear(origin);
        var e = DeltaEOk(LinearToOklab(clipped), LinearToOklab(origin));
        if (e < jnd)
            return clipped;
        double min = 0,
            max = c;
        var minInGamut = true;
        while (max - min > epsilon)
        {
            var chroma = (min + max) / 2;
            var current = OklchToLinear(l, chroma, h);
            if (minInGamut && InGamut(current))
            {
                min = chroma;
                continue;
            }

            clipped = ClipLinear(current);
            e = DeltaEOk(LinearToOklab(clipped), LinearToOklab(current));
            if (e < jnd)
            {
                if (jnd - e < epsilon)
                    return clipped;
                minInGamut = false;
                min = chroma;
            }
            else
            {
                max = chroma;
            }
        }

        return clipped;
    }

    private static Rgba Oklch(double l, double c, double hDeg, double a)
    {
        var lin = _gamutMap ? GamutMapLinear(l, c, hDeg) : OklchToLinear(l, c, hDeg);
        double Clamp(double v) => Math.Clamp(Gamma(Math.Clamp(v, 0, 1)), 0, 1);
        return new Rgba(Clamp(lin.R), Clamp(lin.G), Clamp(lin.B), a);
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
