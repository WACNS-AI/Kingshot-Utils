using System.Globalization;
using System.Net;
using System.Text;

namespace Kingshot_Utils.Features.Intel.Charts;

/// <summary>The already-translated strings an svg carries.</summary>
/// <param name="Label">The <c>aria-label</c>: what the chart says in one sentence.</param>
/// <param name="Min">The lowest value, as text.</param>
/// <param name="Max">The highest value, as text.</param>
/// <param name="Day">How a day reads on the time axis.</param>
public sealed record ChartSvgText(string Label, string Min, string Max, Func<DateOnly, string> Day);

/// <summary>
/// Draws the chart's svg as a string (spec S4 §4.2): a fixed 320 by 140 viewBox that scales with its box, grid lines at the lowest and
/// highest value, one polyline per unbroken run, a dot per marker and, with several lines, each line's name at its end so colour is never
/// the only way to tell them apart. The svg is <c>role="img"</c> and carries <c>data-reveal="draw"</c>, so <c>js/k/reveal.js</c> (loaded by
/// the page that shows a chart) draws the lines in once; without the script, or under reduced motion, the lines are simply there.
/// </summary>
public static class ChartSvg
{
    public static string Render(ChartPlot plot, ChartSvgText text)
    {
        var inv = CultureInfo.InvariantCulture;
        string E(string s) => WebUtility.HtmlEncode(s);
        string N(double n) => n.ToString("0.#", inv);
        var sb = new StringBuilder();
        sb.Append("<svg class=\"k-ichart-svg\" viewBox=\"0 0 ").Append(N(ChartBuilder.Width)).Append(' ').Append(N(ChartBuilder.Height))
            .Append("\" role=\"img\" aria-label=\"").Append(E(text.Label)).Append("\" data-reveal=\"draw\" focusable=\"false\">");
        sb.Append("<line class=\"k-ichart-grid\" x1=\"").Append(N(ChartBuilder.Left)).Append("\" x2=\"").Append(N(ChartBuilder.Right)).Append("\" y1=\"").Append(N(ChartBuilder.Top)).Append("\" y2=\"").Append(N(ChartBuilder.Top)).Append("\" />");
        sb.Append("<line class=\"k-ichart-grid\" x1=\"").Append(N(ChartBuilder.Left)).Append("\" x2=\"").Append(N(ChartBuilder.Right)).Append("\" y1=\"").Append(N(ChartBuilder.Bottom)).Append("\" y2=\"").Append(N(ChartBuilder.Bottom)).Append("\" />");
        Axis(sb, E(text.Max), ChartBuilder.Left - 4, ChartBuilder.Top + 3, "end");
        Axis(sb, E(text.Min), ChartBuilder.Left - 4, ChartBuilder.Bottom + 3, "end");
        Axis(sb, E(text.Day(plot.FirstDay)), ChartBuilder.Left, 132, "start");
        Axis(sb, E(text.Day(plot.MidDay)), (ChartBuilder.Left + ChartBuilder.Right) / 2, 132, "middle");
        Axis(sb, E(text.Day(plot.LastDay)), ChartBuilder.Right, 132, "end");

        foreach (var line in plot.Lines)
        {
            foreach (var run in line.Polylines)
                sb.Append("<polyline class=\"k-ichart-line\" data-series=\"").Append(line.Series).Append("\" data-reveal-line points=\"").Append(run).Append("\" />");
        }

        foreach (var dot in plot.Dots)
        {
            var circle = "<circle class=\"k-ichart-dot\" data-series=\"" + dot.Series + "\" cx=\"" + N(dot.X) + "\" cy=\"" + N(dot.Y) + "\" r=\"3.5\"><title>" + E(dot.Label) + "</title></circle>";
            sb.Append(dot.Href is { Length: > 0 } href ? "<a href=\"" + E(href) + "\" aria-label=\"" + E(dot.Label) + "\">" + circle + "</a>" : circle);
        }

        if (plot.Lines.Count > 1)
        {
            foreach (var line in plot.Lines)
                sb.Append("<text class=\"k-ichart-end\" data-series=\"").Append(line.Series).Append("\" x=\"").Append(N(Math.Min(ChartBuilder.Right, line.EndX))).Append("\" y=\"").Append(N(Math.Max(10, line.EndY - 6)))
                    .Append("\" text-anchor=\"end\">").Append(E(line.Label)).Append("</text>");
        }

        return sb.Append("</svg>").ToString();
    }

    private static void Axis(StringBuilder sb, string encoded, double x, double y, string anchor) =>
        sb.Append("<text class=\"k-ichart-axis\" x=\"").Append(x.ToString("0.#", CultureInfo.InvariantCulture)).Append("\" y=\"").Append(y.ToString("0.#", CultureInfo.InvariantCulture))
            .Append("\" text-anchor=\"").Append(anchor).Append("\">").Append(encoded).Append("</text>");
}
