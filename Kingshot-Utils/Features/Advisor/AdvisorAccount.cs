using System.ComponentModel.DataAnnotations;

namespace Kingshot_Utils.Features.Advisor;

public sealed class AdvisorAccount
{
    [Range(1, 100_000)] public int? Kingdom { get; set; }
    [StringLength(20)] public string? GovernorId { get; set; }
    [StringLength(80)] public string? GovernorName { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Power { get; set; }
    [Range(1, 30)] public int? TownCenter { get; set; }
    [Range(1, 30)] public int? Embassy { get; set; }
    [Range(1, 30)] public int? Range { get; set; }
    [Range(1, 30)] public int? Barracks { get; set; }
    [Range(1, 30)] public int? Stable { get; set; }
    [Range(1, 30)] public int? Academy { get; set; }
    [Range(1, 30)] public int? CommandCenter { get; set; }
    [Range(1, 30)] public int? UpgradeTarget { get; set; }
    public DateTime? UpgradeEndsUtc { get; set; }
    public bool BuilderAvailable { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Bread { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Wood { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Stone { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Iron { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Gems { get; set; }
    [Range(0, 10_000_000)] public int? GeneralMinutes { get; set; }
    [Range(0, 10_000_000)] public int? ConstructionMinutes { get; set; }
    [Range(0, 10_000_000)] public int? ResearchMinutes { get; set; }
    [Range(0, 10_000_000)] public int? TrainingMinutes { get; set; }
    [Range(0, 10_000_000)] public int? HealingMinutes { get; set; }
    public TroopTier[] Troops { get; set; } = Enumerable.Range(1, 11).Select(_ => new TroopTier()).ToArray();
    [StringLength(1000)] public string? Chests { get; set; }
    [StringLength(2000)] public string? Heroes { get; set; }
    [StringLength(2000)] public string? Gear { get; set; }
    [StringLength(1000)] public string? Goal { get; set; }
    [StringLength(100)] public string? EventName { get; set; }
    public DateTime? EventStartUtc { get; set; }
    public DateTime? EventEndUtc { get; set; }
    public bool EventConfirmed { get; set; }
    public bool IsKvkPrep { get; set; }
}

public sealed class TroopTier
{
    [Range(0, 10_000_000)] public int? Infantry { get; set; }
    [Range(0, 10_000_000)] public int? Cavalry { get; set; }
    [Range(0, 10_000_000)] public int? Archers { get; set; }
}
