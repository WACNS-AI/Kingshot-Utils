using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.History;

/// <summary>Polylines for a trend in a 100 × 32 viewBox: days left to right, values bottom to top; a null value breaks the line.</summary>
public static class TrendPath
{
    public const double Width = 100;
    public const double Height = 32;
    private const double Pad = 2;

    public static IReadOnlyList<string> Polylines(IReadOnlyList<Point> points)
    {
        var known = points.Where(p => p.Value is not null).ToList();
        if (known.Count == 0)
            return [];
        var first = points.Min(p => p.Day).DayNumber;
        var span = Math.Max(1, points.Max(p => p.Day).DayNumber - first);
        var min = known.Min(p => p.Value!.Value);
        var max = known.Max(p => p.Value!.Value);
        var range = Math.Max(1, max - min);

        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var p in points.OrderBy(p => p.Day))
        {
            if (p.Value is not { } v)
            {
                Flush();
                continue;
            }

            var x = (p.Day.DayNumber - first) * Width / span;
            var y = Height - Pad - (v - min) * (Height - 2 * Pad) / range;
            if (current.Length > 0)
                current.Append(' ');
            current.Append(x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(y.ToString("0.##", CultureInfo.InvariantCulture));
        }

        Flush();
        return lines;

        void Flush()
        {
            if (current.Length == 0)
                return;
            var s = current.ToString();
            // A single point would draw nothing: give it a short flat stroke so it stays visible.
            lines.Add(s.Contains(' ') ? s : s + " " + s);
            current.Clear();
        }
    }
}
