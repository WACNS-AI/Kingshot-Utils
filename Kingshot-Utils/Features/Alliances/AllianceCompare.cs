using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>Pure side-by-side numbers for two alliances. No I/O, so it is easy to test.</summary>
public static class AllianceCompare
{
    /// <summary>
    /// Bucket labels in display order, derived from the upper bounds (the <c>alliance.tc_bucket_bounds</c> setting): bounds 20, 24, 29 give
    /// "≤20", "21–24", "25–29", "30+".
    /// </summary>
    public static IReadOnlyList<string> TcBucketLabels(IReadOnlyList<int>? bounds = null)
    {
        bounds ??= AllianceSettings.TcBucketBounds.DefaultOf();
        var labels = new List<string>();
        for (var i = 0; i < bounds.Count; i++)
            labels.Add(i == 0 ? "≤" + Number(bounds[0]) : Number(bounds[i - 1] + 1) + "–" + Number(bounds[i]));
        labels.Add(Number(bounds[^1] + 1) + "+");
        return labels;
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    public static AllianceCompareVm Build(AllianceDetailsVm a, AllianceDetailsVm b, IReadOnlyList<int>? tcBounds = null, int? powerBandCount = null)
    {
        tcBounds ??= AllianceSettings.TcBucketBounds.DefaultOf();
        var bandCount = powerBandCount ?? AllianceSettings.PowerBandCount.DefaultOf();
        var (ca, cb) = AllianceColour.Pair((a.Aid, a.Tag), (b.Aid, b.Tag));
        var sideA = Summarize(a, ca, tcBounds, bandCount);
        var sideB = Summarize(b, cb, tcBounds, bandCount);
        return new AllianceCompareVm(sideA, sideB, SplitFor(sideA.TotalPower, sideB.TotalPower)) { TcBucketLabels = TcBucketLabels(tcBounds), PowerBandCount = bandCount };
    }

    /// <summary>A's share of the combined power, in percent. Null unless both totals are known and above 0.</summary>
    public static double? SplitFor(long? totalA, long? totalB)
    {
        if (totalA is not > 0 || totalB is not > 0)
            return null;
        return totalA!.Value * 100.0 / (totalA.Value + totalB!.Value);
    }

    public static AllianceSideVm Summarize(AllianceDetailsVm d, int colourIndex, IReadOnlyList<int>? tcBounds = null, int? powerBandCount = null)
    {
        tcBounds ??= AllianceSettings.TcBucketBounds.DefaultOf();
        var bandCount = powerBandCount ?? AllianceSettings.PowerBandCount.DefaultOf();
        var powers = d.Roster.Where(m => m.Power is not null).Select(m => m.Power!.Value).ToList();
        long? total = powers.Count > 0 ? powers.Sum() : null;
        long? max = powers.Count > 0 ? powers.Max() : null;
        long? average = powers.Count > 0 ? (long)Math.Round((decimal)powers.Sum() / powers.Count, MidpointRounding.AwayFromZero) : null;

        var labels = TcBucketLabels(tcBounds);
        var buckets = labels.ToDictionary(l => l, _ => 0);
        foreach (var level in d.Roster.Where(m => m.TownCenterLevel is not null).Select(m => m.TownCenterLevel!.Value))
        {
            buckets[labels[BucketIndex(level, tcBounds)]]++;
        }

        var bands = new int[bandCount];
        if (max is > 0)
        {
            foreach (var p in powers)
            {
                var band = (int)Math.Min(bandCount - 1, Math.Max(0, Math.Floor((decimal)p * bandCount / max.Value)));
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

    /// <summary>The index of the bucket a Town Center level falls in: the first bound it does not pass, else the last bucket.</summary>
    public static int BucketIndex(int townCenterLevel, IReadOnlyList<int>? bounds = null)
    {
        bounds ??= AllianceSettings.TcBucketBounds.DefaultOf();
        for (var i = 0; i < bounds.Count; i++)
            if (townCenterLevel <= bounds[i])
                return i;
        return bounds.Count;
    }

    public static string BucketFor(int townCenterLevel, IReadOnlyList<int>? bounds = null) => TcBucketLabels(bounds)[BucketIndex(townCenterLevel, bounds)];
}
