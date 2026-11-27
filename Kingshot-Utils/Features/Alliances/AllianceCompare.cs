namespace Kingshot_Utils.Features.Alliances;

/// <summary>Pure side-by-side numbers for two alliances. No I/O, so it is easy to test.</summary>
public static class AllianceCompare
{
    public const string TcUpTo20 = "≤20";
    public const string Tc21To24 = "21–24";
    public const string Tc25To29 = "25–29";
    public const string Tc30Plus = "30+";

    /// <summary>Bucket labels in display order.</summary>
    public static readonly IReadOnlyList<string> TcBucketLabels = [TcUpTo20, Tc21To24, Tc25To29, Tc30Plus];

    public const int PowerBandCount = 10;

    public static AllianceCompareVm Build(AllianceDetailsVm a, AllianceDetailsVm b)
    {
        var (ca, cb) = AllianceColour.Pair((a.Aid, a.Tag), (b.Aid, b.Tag));
        var sideA = Summarize(a, ca);
        var sideB = Summarize(b, cb);
        return new AllianceCompareVm(sideA, sideB, SplitFor(sideA.TotalPower, sideB.TotalPower));
    }

    /// <summary>A's share of the combined power, in percent. Null unless both totals are known and above 0.</summary>
    public static double? SplitFor(long? totalA, long? totalB)
    {
        if (totalA is not > 0 || totalB is not > 0)
            return null;
        return totalA!.Value * 100.0 / (totalA.Value + totalB!.Value);
    }

    public static AllianceSideVm Summarize(AllianceDetailsVm d, int colourIndex)
    {
        var powers = d.Roster.Where(m => m.Power is not null).Select(m => m.Power!.Value).ToList();
        long? total = powers.Count > 0 ? powers.Sum() : null;
        long? max = powers.Count > 0 ? powers.Max() : null;
        long? average = powers.Count > 0 ? (long)Math.Round((decimal)powers.Sum() / powers.Count, MidpointRounding.AwayFromZero) : null;

        var buckets = TcBucketLabels.ToDictionary(l => l, _ => 0);
        foreach (var level in d.Roster.Where(m => m.TownCenterLevel is not null).Select(m => m.TownCenterLevel!.Value))
        {
            buckets[BucketFor(level)]++;
        }

        var bands = new int[PowerBandCount];
        if (max is > 0)
        {
            foreach (var p in powers)
            {
                var band = (int)Math.Min(PowerBandCount - 1, Math.Max(0, Math.Floor((decimal)p * PowerBandCount / max.Value)));
                bands[band]++;
            }
        }

        return new AllianceSideVm
        {
            Kid = d.Kid,
            Tag = d.Tag,
            Aid = d.Aid,
            Name = d.Name,
            FlagUrl = d.FlagUrl,
            ColourIndex = colourIndex,
            MemberCount = d.Roster.Count,
            TotalPower = total,
            AveragePower = average,
            MaxPower = max,
            TcBuckets = buckets,
            PowerBands = bands,
        };
    }

    public static string BucketFor(int townCenterLevel) =>
        townCenterLevel switch
        {
            <= 20 => TcUpTo20,
            <= 24 => Tc21To24,
            <= 29 => Tc25To29,
            _ => Tc30Plus,
        };
}
