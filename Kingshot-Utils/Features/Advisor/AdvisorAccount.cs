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
    [StringLength(120)] public string? AllianceTag { get; set; }
    [StringLength(120)] public string? AllianceName { get; set; }
    [StringLength(120)] public string? PreferredLanguage { get; set; }
    [StringLength(120)] public string? GovernorOffice { get; set; }
    [StringLength(120)] public string? GovernorSkins { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Kills { get; set; }
    [Range(0, 9_000_000_000_000)] public long? TroopLosses { get; set; }
    [Range(0, 9_000_000_000_000)] public long? TroopPower { get; set; }
    [Range(0, 9_000_000_000_000)] public long? BuildingPower { get; set; }
    [Range(0, 9_000_000_000_000)] public long? ResearchPower { get; set; }
    [Range(0, 9_000_000_000_000)] public long? GovernorGearPower { get; set; }
    [Range(0, 9_000_000_000_000)] public long? HeroPower { get; set; }
    [Range(0, int.MaxValue)] public int? Vip { get; set; }
    [Range(0, int.MaxValue)] public int? TruegoldLevel { get; set; }
    [Range(0, int.MaxValue)] public int? AllianceRank { get; set; }
    [Range(0, int.MaxValue)] public int? PowerRank { get; set; }
    [Range(0, int.MaxValue)] public int? KillsRank { get; set; }
    [Range(0, int.MaxValue)] public int? TownCenterRank { get; set; }
    [Range(0, int.MaxValue)] public int? MysticTrialsStage { get; set; }
    [Range(0, int.MaxValue)] public int? MigrantScore { get; set; }
    [Range(0, int.MaxValue)] public int? BattleVictories { get; set; }
    [Range(0, int.MaxValue)] public int? BattleDefeats { get; set; }
    [Range(0, int.MaxValue)] public int? AttackerVictories { get; set; }
    [Range(0, int.MaxValue)] public int? AttackerDefeats { get; set; }
    [Range(0, int.MaxValue)] public int? DefenderVictories { get; set; }
    [Range(0, int.MaxValue)] public int? DefenderDefeats { get; set; }
    [Range(0, int.MaxValue)] public int? SuccessfulScouts { get; set; }
    [Range(0, int.MaxValue)] public int? MapX { get; set; }
    [Range(0, int.MaxValue)] public int? MapY { get; set; }
    [Range(1, 30)] public int? Mill { get; set; }
    [Range(1, 30)] public int? Sawmill { get; set; }
    [Range(1, 30)] public int? Quarry { get; set; }
    [Range(1, 30)] public int? IronMine { get; set; }
    [Range(1, 30)] public int? Infirmary { get; set; }
    [Range(1, 30)] public int? Storehouse { get; set; }
    [Range(1, 30)] public int? Arena { get; set; }
    [Range(1, 30)] public int? Watchtower { get; set; }
    [Range(1, 30)] public int? Monument { get; set; }
    [Range(1, 30)] public int? GuardStation { get; set; }
    [Range(1, 30)] public int? DrillCamp { get; set; }
    [Range(1, 30)] public int? EnlistmentOffice { get; set; }
    [Range(1, 30)] public int? HeroHall { get; set; }
    [Range(1, 30)] public int? CourtOfJustice { get; set; }
    [Range(1, 30)] public int? WarAcademy { get; set; }
    [Range(1, 30)] public int? Barrier { get; set; }
    [Range(1, 30)] public int? DefenseTower { get; set; }
    [Range(1, 30)] public int? House { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Gold { get; set; }
    [Range(0, 9_000_000_000_000)] public long? GovernorStamina { get; set; }
    [Range(0, 9_000_000_000_000)] public long? BreadInChests { get; set; }
    [Range(0, 9_000_000_000_000)] public long? WoodInChests { get; set; }
    [Range(0, 9_000_000_000_000)] public long? StoneInChests { get; set; }
    [Range(0, 9_000_000_000_000)] public long? IronInChests { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Truegold { get; set; }
    [Range(0, 9_000_000_000_000)] public long? TemperedTruegold { get; set; }
    [Range(0, 9_000_000_000_000)] public long? UniversalHeroShards { get; set; }
    [Range(0, 9_000_000_000_000)] public long? HeroXp { get; set; }
    [Range(0, 9_000_000_000_000)] public long? HeroGearXp { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Forgehammers { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Mithril { get; set; }
    [Range(0, 9_000_000_000_000)] public long? Satin { get; set; }
    [Range(0, 9_000_000_000_000)] public long? GildedThreads { get; set; }
    [Range(0, 9_000_000_000_000)] public long? ArtisansVision { get; set; }
    [Range(0, 9_000_000_000_000)] public long? CharmGuides { get; set; }
    [Range(0, 9_000_000_000_000)] public long? CharmDesigns { get; set; }
    [Range(0, 9_000_000_000_000)] public long? PetFood { get; set; }
    [Range(0, 9_000_000_000_000)] public long? PetMarks { get; set; }
    [Range(0, 9_000_000_000_000)] public long? PetSerum { get; set; }
    [Range(0, int.MaxValue)] public int? MarchQueue { get; set; }
    [Range(0, int.MaxValue)] public int? DeploymentCapacity { get; set; }
    [Range(0, int.MaxValue)] public int? TrainingCapacity { get; set; }
    [Range(0, int.MaxValue)] public int? TroopCapacity { get; set; }
    [Range(0, int.MaxValue)] public int? InjuredTroops { get; set; }
    [Range(0, int.MaxValue)] public int? InfirmaryCapacity { get; set; }
    [Range(0, 100_000)] public decimal? MarchSpeed { get; set; }
    [Range(0, 100_000)] public decimal? TrainingSpeed { get; set; }
    [Range(0, 100_000)] public decimal? HealingSpeed { get; set; }
    [Range(0, 100_000)] public decimal? SquadAttack { get; set; }
    [Range(0, 100_000)] public decimal? SquadDefense { get; set; }
    [Range(0, 100_000)] public decimal? SquadLethality { get; set; }
    [Range(0, 100_000)] public decimal? SquadHealth { get; set; }
    [Range(0, 100_000)] public decimal? InfantryAttack { get; set; }
    [Range(0, 100_000)] public decimal? InfantryDefense { get; set; }
    [Range(0, 100_000)] public decimal? InfantryHealth { get; set; }
    [Range(0, 100_000)] public decimal? InfantryLethality { get; set; }
    [Range(0, 100_000)] public decimal? CavalryAttack { get; set; }
    [Range(0, 100_000)] public decimal? CavalryDefense { get; set; }
    [Range(0, 100_000)] public decimal? CavalryHealth { get; set; }
    [Range(0, 100_000)] public decimal? CavalryLethality { get; set; }
    [Range(0, 100_000)] public decimal? ArcherAttack { get; set; }
    [Range(0, 100_000)] public decimal? ArcherDefense { get; set; }
    [Range(0, 100_000)] public decimal? ArcherHealth { get; set; }
    [Range(0, 100_000)] public decimal? ArcherLethality { get; set; }
    [Range(0, 100_000)] public decimal? DefenderAttack { get; set; }
    [Range(0, 100_000)] public decimal? DefenderDefense { get; set; }
    [Range(0, 100_000)] public decimal? TerritoryDefenderAttack { get; set; }
    [Range(0, 100_000)] public decimal? TerritoryDefenderDefense { get; set; }
    [Range(0, 100_000)] public decimal? BreadGatheringSpeed { get; set; }
    [Range(0, 100_000)] public decimal? WoodGatheringSpeed { get; set; }
    [Range(0, 100_000)] public decimal? StoneGatheringSpeed { get; set; }
    [Range(0, 100_000)] public decimal? IronGatheringSpeed { get; set; }
    [Range(0, 100_000)] public decimal? ConstructionSpeed { get; set; }
    [Range(0, 100_000)] public decimal? ResearchSpeed { get; set; }
    [Range(0, 100_000)] public decimal? HuntingMarchSpeed { get; set; }
    [StringLength(12000)] public string? TrackedHeroes { get; set; }
    [StringLength(12000)] public string? TrackedGovernorGear { get; set; }
    [StringLength(12000)] public string? HeroSkills { get; set; }
    [StringLength(12000)] public string? HeroEquipment { get; set; }
    [StringLength(12000)] public string? GovernorCharms { get; set; }
    [StringLength(12000)] public string? Pets { get; set; }
    [StringLength(12000)] public string? Research { get; set; }
    [StringLength(12000)] public string? AdditionalAccountDetails { get; set; }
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
    public AdvisorPromotionInput? Promotion { get; set; }
    public AdvisorGoalInput? UpgradeGoal { get; set; }
    [EnumDataType(typeof(AdvisorPriority))] public AdvisorPriority Priority { get; set; }
    [EnumDataType(typeof(AdvisorActivity))] public AdvisorActivity ScoringActivity { get; set; }
    [Range(0, 168)] public int EventPlanningHours { get; set; } = 48;
    [Range(0, 10_000_000)] public int GeneralReserveMinutes { get; set; }
    [Range(0, 10_000_000)] public int ConstructionReserveMinutes { get; set; }
    [Range(0, 10_000_000)] public int ResearchReserveMinutes { get; set; }
    [Range(0, 10_000_000)] public int TrainingReserveMinutes { get; set; }
}

public sealed class TroopTier
{
    [Range(0, 10_000_000)] public int? Infantry { get; set; }
    [Range(0, 10_000_000)] public int? Cavalry { get; set; }
    [Range(0, 10_000_000)] public int? Archers { get; set; }
}
