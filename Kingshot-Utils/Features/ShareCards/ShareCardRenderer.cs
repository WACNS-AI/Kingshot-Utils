using System.Globalization;
using System.Text;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// Draws a 1200x630 share card (SkiaSharp + HarfBuzz) on the Night aurora ground, in the family of img/k/og-default.png:
/// the crest, the name, a tag chip, the kingdom and one headline number. Arabic names are shaped by HarfBuzz with Noto Sans
/// Arabic; a character neither bundled font has is dropped rather than drawn as an empty box.
/// </summary>
public sealed class ShareCardRenderer : IShareCardPainter, IDisposable
{
    public const int Width = 1200;
    public const int Height = 630;

    private readonly SKTypeface _inter400;
    private readonly SKTypeface _inter800;
    private readonly SKTypeface _arabic;

    public ShareCardRenderer(string? fontDirectory = null)
    {
        var dir = fontDirectory ?? Path.Combine(AppContext.BaseDirectory, "Assets", "fonts");
        _inter400 = Load(dir, "Inter-400.ttf");
        _inter800 = Load(dir, "Inter-800.ttf");
        _arabic = Load(dir, "NotoSansArabic-700.ttf");
    }

    private static SKTypeface Load(string dir, string file) =>
        SKTypeface.FromFile(Path.Combine(dir, file)) ?? throw new FileNotFoundException("Share-card font missing", file);

    public void Dispose()
    {
        _inter400.Dispose();
        _inter800.Dispose();
        _arabic.Dispose();
    }

    /// <summary>1.2M, 345K, 987: what fits a card.</summary>
    public static string Compact(long? n) =>
        n switch
        {
            null => "–",
            >= 1_000_000_000 => (n.Value / 1_000_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "B",
            >= 1_000_000 => (n.Value / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M",
            >= 10_000 => (n.Value / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K",
            _ => n.Value.ToString(CultureInfo.InvariantCulture),
        };

    public byte[] Render(ShareCardFields f)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        DrawGround(c);
        DrawCrest(c, 72, 56, 0.95f);

        using var brand = Paint(new SKColor(0x8E, 0x8E, 0x96));
        DrawText(c, string.IsNullOrWhiteSpace(f.SiteName) ? "Kingdom Command" : Clean(f.SiteName), 170, 118, 30, _inter800, brand, 520);

        var chipRight = 72f;
        // Name: large, shrunk to fit one line.
        using var white = Paint(new SKColor(0xF5, 0xF5, 0xF7));
        var size = 96f;
        var name = Clean(f.Title);
        while (size > 54 && Measure(name, size, _inter800) > 1056)
            size -= 4;
        DrawText(c, name, 72, 290, size, _inter800, white, 1056);

        // Tag chip and kingdom, one line.
        var x = 72f;
        if (!string.IsNullOrWhiteSpace(f.Tag))
        {
            var tag = Clean(f.Tag!);
            var w = Math.Min(Measure(tag, 38, _inter800), 360);
            using var chip = new SKPaint { IsAntialias = true, Color = new SKColor(0x7B, 0x5B, 0xFF, 70) };
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = new SKColor(0x7B, 0x5B, 0xFF, 200) };
            var rect = new SKRoundRect(new SKRect(x, 322, x + w + 48, 322 + 64), 32);
            c.DrawRoundRect(rect, chip);
            c.DrawRoundRect(rect, edge);
            DrawText(c, tag, x + 24, 322 + 45, 38, _inter800, white, 360);
            x += w + 48 + 24;
        }

        if (f.Kid is { } kid)
        {
            using var grey = Paint(new SKColor(0x8E, 0x8E, 0x96));
            DrawText(c, "Kingdom " + kid.ToString(CultureInfo.InvariantCulture), x, 322 + 46, 38, _inter400, grey, 1200 - x - chipRight);
        }

        // Headline number.
        using var label = Paint(new SKColor(0x8E, 0x8E, 0x96));
        DrawText(c, Clean(f.HeadlineLabel).ToUpperInvariant(), 72, 452, 28, _inter800, label, 600);
        using var accent = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(72, 480), new SKPoint(520, 580), [new SKColor(0x7B, 0x5B, 0xFF), new SKColor(0x00, 0xD4, 0xFF)], SKShaderTileMode.Clamp),
        };
        DrawText(c, Clean(f.HeadlineValue), 72, 570, 120, _inter800, accent, 1056);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKPaint Paint(SKColor color) => new() { IsAntialias = true, Color = color };

    private static void DrawGround(SKCanvas c)
    {
        c.Clear(SKColors.Black);
        Glow(c, 330, 40, 620, new SKColor(0x5B, 0x2B, 0xFF), 0.55f);
        Glow(c, 900, 650, 560, new SKColor(0x00, 0xC6, 0xFF), 0.38f);
        Glow(c, 1060, 120, 420, new SKColor(0xB0, 0x4B, 0xFF), 0.32f);
    }

    private static void Glow(SKCanvas c, float cx, float cy, float r, SKColor color, float alpha)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(new SKPoint(cx, cy), r, [color.WithAlpha((byte)(alpha * 255)), color.WithAlpha(0)], SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, Width, Height, p);
    }

    // The crest of img/k/mark-on-dark.svg (viewBox 64 x 72), drawn at x,y and scale (1 = 64 x 72 px).
    private void DrawCrest(SKCanvas c, float x, float y, float s)
    {
        s *= 1.25f;
        c.Save();
        c.Translate(x, y);
        c.Scale(s);
        using var rim = SKPath.ParseSvgPathData("M32 2 L61 12 V42 C61 54 47 63 32 70 C17 63 3 54 3 42 V12 Z");
        using var face = SKPath.ParseSvgPathData("M32 6.6 L57 15.2 V41.4 C57 51.6 44.6 59.4 32 65.4 C19.4 59.4 7 51.6 7 41.4 V15.2 Z");
        using var k = SKPath.ParseSvgPathData("M18 19 H24.5 V31.5 L36.5 19 H45 L31.5 33.5 L46 49 H37.5 L27 37.5 L24.5 40 V49 H18 Z");
        using var rimPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(6, 2), new SKPoint(58, 70), [SKColors.White, new SKColor(0x9A, 0xA7, 0xC9), new SKColor(0xF1, 0xF4, 0xFF), new SKColor(0x8B, 0x97, 0xBD)], [0, .45f, .6f, 1], SKShaderTileMode.Clamp),
        };
        using var facePaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(14, 8), new SKPoint(50, 66), [new SKColor(0x3B, 0x4A, 0x9A), new SKColor(0x1C, 0x25, 0x60)], SKShaderTileMode.Clamp),
        };
        using var auroraPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(7, 66), new SKPoint(57, 30), [new SKColor(0x00, 0xD4, 0xFF, 153), new SKColor(0x7B, 0x5B, 0xFF, 77), new SKColor(0x7B, 0x5B, 0xFF, 0)], [0, .55f, 1], SKShaderTileMode.Clamp),
        };
        using var ink = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 19), new SKPoint(0, 49), [SKColors.White, new SKColor(0xB4, 0xBF, 0xDF)], SKShaderTileMode.Clamp),
        };
        c.DrawPath(rim, rimPaint);
        c.DrawPath(face, facePaint);
        c.DrawPath(face, auroraPaint);
        c.DrawPath(k, ink);
        c.Restore();
    }

    private static bool IsArabic(string text) => text.Any(ch => ch is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF' or >= '\uFB50' and <= '\uFEFF');

    /// <summary>Removes control characters and anything none of the bundled fonts can draw; caps the length.</summary>
    private string Clean(string text)
    {
        var arabic = IsArabic(text);
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if (cp is 0x200C or 0x200D or 0x200E or 0x200F)
            {
                if (arabic)
                    sb.Append(rune.ToString());
                continue;
            }

            if (Rune.IsControl(rune))
                continue;
            if (arabic ? _arabic.ContainsGlyph(cp) : _inter800.ContainsGlyph(cp))
                sb.Append(rune.ToString());
            if (sb.Length >= 80)
                break;
        }

        return sb.ToString().Trim();
    }

    private SKTypeface FaceFor(string text, SKTypeface latin) => IsArabic(text) ? _arabic : latin;

    private float Measure(string text, float size, SKTypeface latin)
    {
        var face = FaceFor(text, latin);
        using var font = new SKFont(face, size);
        using var shaper = new SKShaper(face);
        return shaper.Shape(text, font).Width;
    }

    private void DrawText(SKCanvas c, string text, float x, float baseline, float size, SKTypeface latin, SKPaint paint, float maxWidth)
    {
        if (text.Length == 0)
            return;
        var face = FaceFor(text, latin);
        using var font = new SKFont(face, size) { Edging = SKFontEdging.SubpixelAntialias };
        using var shaper = new SKShaper(face);
        while (text.Length > 1 && shaper.Shape(text, font).Width > maxWidth)
            text = TrimOne(text);
        c.DrawShapedText(shaper, text, x, baseline, font, paint);
    }

    private static string TrimOne(string text)
    {
        var s = text.TrimEnd('…');
        var last = char.IsLowSurrogate(s[^1]) && s.Length > 1 ? 2 : 1;
        s = s[..^last].TrimEnd();
        return s + "…";
    }
}
