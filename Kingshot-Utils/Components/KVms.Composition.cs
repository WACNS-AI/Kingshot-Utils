namespace Kingshot_Utils.Components;

/// <summary>
/// A ring (<c>K/_Ring</c>): a share drawn as a filled arc around a solid face that carries the figure. <see cref="Value"/> is 0 to 100,
/// <see cref="Big"/> the centre figure ("31%"), <see cref="Small"/> the line under it ("top 10"), <see cref="Label"/> the accessible name
/// ("Top 10 players hold 31% of Kingdom 238's power"), <see cref="Size"/> the outer size in pixels and <see cref="Series"/> the
/// <c>--k-series-n</c> colour (1 to 6).
/// </summary>
public sealed record KRingVm(double Value, string Big, string? Small, string Label, int Size = 88, int Series = 1);

/// <summary>One division of a <see cref="KDivisionStripVm"/>: its label ("25–29") and how many players are in it.</summary>
public sealed record KDivisionVm(string Label, int Count);

/// <summary>
/// A division strip (<c>K/_DivisionStrip</c>): one bar split into town-centre divisions by player count, in the order given (highest first),
/// each segment a <c>--k-series-n</c> colour, a text legend under it with each label and count, and an optional <see cref="Coverage"/> line.
/// <see cref="Title"/> names the strip (the kingdom); <see cref="Prefix"/> is put before each label in the legend ("TC").
/// </summary>
public sealed record KDivisionStripVm(string Title, IReadOnlyList<KDivisionVm> Divisions, string Prefix, string? Coverage = null)
{
    public int Total => Divisions.Sum(d => d.Count);
}
