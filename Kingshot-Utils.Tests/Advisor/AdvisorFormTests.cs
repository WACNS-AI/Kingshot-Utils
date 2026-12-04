using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>
/// The advisor form as the page renders it: the exact set of names it posts (pinned before the stage 4 rebuild, so a renamed or
/// dropped field fails here instead of silently saving nothing), a save of the rendered form that reads every value back, and
/// each of its buttons.
/// </summary>
public sealed class AdvisorFormTests
{
    private static SiteFactory NewSite() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory()).WithConfig("Jobs:Enabled", "false");

    private static readonly string[] Names =
    [
        "Account.Academy",
        "Account.AdditionalAccountDetails",
        "Account.AllianceName",
        "Account.AllianceRank",
        "Account.AllianceTag",
        "Account.ArcherAttack",
        "Account.ArcherDefense",
        "Account.ArcherHealth",
        "Account.ArcherLethality",
        "Account.Arena",
        "Account.ArtisansVision",
        "Account.AttackerDefeats",
        "Account.AttackerVictories",
        "Account.Barracks",
        "Account.Barrier",
        "Account.BattleDefeats",
        "Account.BattleVictories",
        "Account.Bread",
        "Account.BreadGatheringSpeed",
        "Account.BreadInChests",
        "Account.BuilderAvailable",
        "Account.BuildingPower",
        "Account.CavalryAttack",
        "Account.CavalryDefense",
        "Account.CavalryHealth",
        "Account.CavalryLethality",
        "Account.CharmDesigns",
        "Account.CharmGuides",
        "Account.Chests",
        "Account.CommandCenter",
        "Account.ConstructionMinutes",
        "Account.ConstructionReserveMinutes",
        "Account.ConstructionSpeed",
        "Account.CourtOfJustice",
        "Account.DefenderAttack",
        "Account.DefenderDefeats",
        "Account.DefenderDefense",
        "Account.DefenderVictories",
        "Account.DefenseTower",
        "Account.DeploymentCapacity",
        "Account.DrillCamp",
        "Account.Embassy",
        "Account.EnlistmentOffice",
        "Account.EventConfirmed",
        "Account.EventEndUtc",
        "Account.EventName",
        "Account.EventPlanningHours",
        "Account.EventStartUtc",
        "Account.Forgehammers",
        "Account.Gear",
        "Account.Gems",
        "Account.GeneralMinutes",
        "Account.GeneralReserveMinutes",
        "Account.GildedThreads",
        "Account.Goal",
        "Account.Gold",
        "Account.GovernorCharms",
        "Account.GovernorGearPower",
        "Account.GovernorId",
        "Account.GovernorName",
        "Account.GovernorOffice",
        "Account.GovernorSkins",
        "Account.GovernorStamina",
        "Account.GuardStation",
        "Account.HealingMinutes",
        "Account.HealingSpeed",
        "Account.HeroEquipment",
        "Account.HeroGearXp",
        "Account.HeroHall",
        "Account.HeroPower",
        "Account.HeroSkills",
        "Account.HeroXp",
        "Account.Heroes",
        "Account.House",
        "Account.HuntingMarchSpeed",
        "Account.InfantryAttack",
        "Account.InfantryDefense",
        "Account.InfantryHealth",
        "Account.InfantryLethality",
        "Account.Infirmary",
        "Account.InfirmaryCapacity",
        "Account.InjuredTroops",
        "Account.Iron",
        "Account.IronGatheringSpeed",
        "Account.IronInChests",
        "Account.IronMine",
        "Account.IsKvkPrep",
        "Account.Kills",
        "Account.KillsRank",
        "Account.Kingdom",
        "Account.MapX",
        "Account.MapY",
        "Account.MarchQueue",
        "Account.MarchSpeed",
        "Account.MigrantScore",
        "Account.Mill",
        "Account.Mithril",
        "Account.Monument",
        "Account.MysticTrialsStage",
        "Account.PetFood",
        "Account.PetMarks",
        "Account.PetSerum",
        "Account.Pets",
        "Account.Power",
        "Account.PowerRank",
        "Account.PreferredLanguage",
        "Account.Priority",
        "Account.Promotion.Bread",
        "Account.Promotion.Count",
        "Account.Promotion.CurrentPoints",
        "Account.Promotion.DurationMinutes",
        "Account.Promotion.EndsUtc",
        "Account.Promotion.Iron",
        "Account.Promotion.PointsPerTroop",
        "Account.Promotion.ScoringConfirmed",
        "Account.Promotion.SourceTier",
        "Account.Promotion.StartsUtc",
        "Account.Promotion.Stone",
        "Account.Promotion.TargetPoints",
        "Account.Promotion.TargetTier",
        "Account.Promotion.TroopType",
        "Account.Promotion.Wood",
        "Account.Quarry",
        "Account.Range",
        "Account.Research",
        "Account.ResearchMinutes",
        "Account.ResearchPower",
        "Account.ResearchReserveMinutes",
        "Account.ResearchSpeed",
        "Account.Satin",
        "Account.Sawmill",
        "Account.ScoringActivity",
        "Account.SquadAttack",
        "Account.SquadDefense",
        "Account.SquadHealth",
        "Account.SquadLethality",
        "Account.Stable",
        "Account.Stone",
        "Account.StoneGatheringSpeed",
        "Account.StoneInChests",
        "Account.Storehouse",
        "Account.SuccessfulScouts",
        "Account.TemperedTruegold",
        "Account.TerritoryDefenderAttack",
        "Account.TerritoryDefenderDefense",
        "Account.TownCenter",
        "Account.TownCenterRank",
        "Account.TrackedGovernorGear",
        "Account.TrackedHeroes",
        "Account.TrainingCapacity",
        "Account.TrainingMinutes",
        "Account.TrainingReserveMinutes",
        "Account.TrainingSpeed",
        "Account.TroopCapacity",
        "Account.TroopLosses",
        "Account.TroopPower",
        "Account.Troops[0].Archers",
        "Account.Troops[0].Cavalry",
        "Account.Troops[0].Infantry",
        "Account.Troops[10].Archers",
        "Account.Troops[10].Cavalry",
        "Account.Troops[10].Infantry",
        "Account.Troops[1].Archers",
        "Account.Troops[1].Cavalry",
        "Account.Troops[1].Infantry",
        "Account.Troops[2].Archers",
        "Account.Troops[2].Cavalry",
        "Account.Troops[2].Infantry",
        "Account.Troops[3].Archers",
        "Account.Troops[3].Cavalry",
        "Account.Troops[3].Infantry",
        "Account.Troops[4].Archers",
        "Account.Troops[4].Cavalry",
        "Account.Troops[4].Infantry",
        "Account.Troops[5].Archers",
        "Account.Troops[5].Cavalry",
        "Account.Troops[5].Infantry",
        "Account.Troops[6].Archers",
        "Account.Troops[6].Cavalry",
        "Account.Troops[6].Infantry",
        "Account.Troops[7].Archers",
        "Account.Troops[7].Cavalry",
        "Account.Troops[7].Infantry",
        "Account.Troops[8].Archers",
        "Account.Troops[8].Cavalry",
        "Account.Troops[8].Infantry",
        "Account.Troops[9].Archers",
        "Account.Troops[9].Cavalry",
        "Account.Troops[9].Infantry",
        "Account.Truegold",
        "Account.TruegoldLevel",
        "Account.UniversalHeroShards",
        "Account.UpgradeEndsUtc",
        "Account.UpgradeGoal.BuilderReadyUtc",
        "Account.UpgradeGoal.Builders",
        "Account.UpgradeGoal.DeadlineUtc",
        "Account.UpgradeGoal.SecondBuilderReadyUtc",
        "Account.UpgradeGoal.Target",
        "Account.UpgradeGoal.TroopType",
        "Account.UpgradeTarget",
        "Account.Vip",
        "Account.WarAcademy",
        "Account.Watchtower",
        "Account.Wood",
        "Account.WoodGatheringSpeed",
        "Account.WoodInChests",
        "__Invariant",
    ];

    private static readonly string[] Invariant =
    [
        "Account.Academy",
        "Account.AllianceRank",
        "Account.ArcherAttack",
        "Account.ArcherDefense",
        "Account.ArcherHealth",
        "Account.ArcherLethality",
        "Account.Arena",
        "Account.ArtisansVision",
        "Account.AttackerDefeats",
        "Account.AttackerVictories",
        "Account.Barracks",
        "Account.Barrier",
        "Account.BattleDefeats",
        "Account.BattleVictories",
        "Account.Bread",
        "Account.BreadGatheringSpeed",
        "Account.BreadInChests",
        "Account.BuildingPower",
        "Account.CavalryAttack",
        "Account.CavalryDefense",
        "Account.CavalryHealth",
        "Account.CavalryLethality",
        "Account.CharmDesigns",
        "Account.CharmGuides",
        "Account.CommandCenter",
        "Account.ConstructionMinutes",
        "Account.ConstructionReserveMinutes",
        "Account.ConstructionSpeed",
        "Account.CourtOfJustice",
        "Account.DefenderAttack",
        "Account.DefenderDefeats",
        "Account.DefenderDefense",
        "Account.DefenderVictories",
        "Account.DefenseTower",
        "Account.DeploymentCapacity",
        "Account.DrillCamp",
        "Account.Embassy",
        "Account.EnlistmentOffice",
        "Account.EventEndUtc",
        "Account.EventPlanningHours",
        "Account.EventStartUtc",
        "Account.Forgehammers",
        "Account.Gems",
        "Account.GeneralMinutes",
        "Account.GeneralReserveMinutes",
        "Account.GildedThreads",
        "Account.Gold",
        "Account.GovernorGearPower",
        "Account.GovernorStamina",
        "Account.GuardStation",
        "Account.HealingMinutes",
        "Account.HealingSpeed",
        "Account.HeroGearXp",
        "Account.HeroHall",
        "Account.HeroPower",
        "Account.HeroXp",
        "Account.House",
        "Account.HuntingMarchSpeed",
        "Account.InfantryAttack",
        "Account.InfantryDefense",
        "Account.InfantryHealth",
        "Account.InfantryLethality",
        "Account.Infirmary",
        "Account.InfirmaryCapacity",
        "Account.InjuredTroops",
        "Account.Iron",
        "Account.IronGatheringSpeed",
        "Account.IronInChests",
        "Account.IronMine",
        "Account.Kills",
        "Account.KillsRank",
        "Account.Kingdom",
        "Account.MapX",
        "Account.MapY",
        "Account.MarchQueue",
        "Account.MarchSpeed",
        "Account.MigrantScore",
        "Account.Mill",
        "Account.Mithril",
        "Account.Monument",
        "Account.MysticTrialsStage",
        "Account.PetFood",
        "Account.PetMarks",
        "Account.PetSerum",
        "Account.Power",
        "Account.PowerRank",
        "Account.Promotion.Bread",
        "Account.Promotion.Count",
        "Account.Promotion.CurrentPoints",
        "Account.Promotion.DurationMinutes",
        "Account.Promotion.EndsUtc",
        "Account.Promotion.Iron",
        "Account.Promotion.PointsPerTroop",
        "Account.Promotion.SourceTier",
        "Account.Promotion.StartsUtc",
        "Account.Promotion.Stone",
        "Account.Promotion.TargetPoints",
        "Account.Promotion.TargetTier",
        "Account.Promotion.Wood",
        "Account.Quarry",
        "Account.Range",
        "Account.ResearchMinutes",
        "Account.ResearchPower",
        "Account.ResearchReserveMinutes",
        "Account.ResearchSpeed",
        "Account.Satin",
        "Account.Sawmill",
        "Account.SquadAttack",
        "Account.SquadDefense",
        "Account.SquadHealth",
        "Account.SquadLethality",
        "Account.Stable",
        "Account.Stone",
        "Account.StoneGatheringSpeed",
        "Account.StoneInChests",
        "Account.Storehouse",
        "Account.SuccessfulScouts",
        "Account.TemperedTruegold",
        "Account.TerritoryDefenderAttack",
        "Account.TerritoryDefenderDefense",
        "Account.TownCenter",
        "Account.TownCenterRank",
        "Account.TrainingCapacity",
        "Account.TrainingMinutes",
        "Account.TrainingReserveMinutes",
        "Account.TrainingSpeed",
        "Account.TroopCapacity",
        "Account.TroopLosses",
        "Account.TroopPower",
        "Account.Troops[0].Archers",
        "Account.Troops[0].Cavalry",
        "Account.Troops[0].Infantry",
        "Account.Troops[10].Archers",
        "Account.Troops[10].Cavalry",
        "Account.Troops[10].Infantry",
        "Account.Troops[1].Archers",
        "Account.Troops[1].Cavalry",
        "Account.Troops[1].Infantry",
        "Account.Troops[2].Archers",
        "Account.Troops[2].Cavalry",
        "Account.Troops[2].Infantry",
        "Account.Troops[3].Archers",
        "Account.Troops[3].Cavalry",
        "Account.Troops[3].Infantry",
        "Account.Troops[4].Archers",
        "Account.Troops[4].Cavalry",
        "Account.Troops[4].Infantry",
        "Account.Troops[5].Archers",
        "Account.Troops[5].Cavalry",
        "Account.Troops[5].Infantry",
        "Account.Troops[6].Archers",
        "Account.Troops[6].Cavalry",
        "Account.Troops[6].Infantry",
        "Account.Troops[7].Archers",
        "Account.Troops[7].Cavalry",
        "Account.Troops[7].Infantry",
        "Account.Troops[8].Archers",
        "Account.Troops[8].Cavalry",
        "Account.Troops[8].Infantry",
        "Account.Troops[9].Archers",
        "Account.Troops[9].Cavalry",
        "Account.Troops[9].Infantry",
        "Account.Truegold",
        "Account.TruegoldLevel",
        "Account.UniversalHeroShards",
        "Account.UpgradeEndsUtc",
        "Account.UpgradeGoal.BuilderReadyUtc",
        "Account.UpgradeGoal.Builders",
        "Account.UpgradeGoal.DeadlineUtc",
        "Account.UpgradeGoal.SecondBuilderReadyUtc",
        "Account.UpgradeTarget",
        "Account.Vip",
        "Account.WarAcademy",
        "Account.Watchtower",
        "Account.Wood",
        "Account.WoodGatheringSpeed",
        "Account.WoodInChests",
    ];

    [Fact]
    public async Task The_form_offers_exactly_the_advisor_fields()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-form-names"));
        var form = RenderedForm.One(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync(), "/advisor");

        Assert.Equal("post", form.Method);
        Assert.True(form.HasAntiforgeryToken);
        Assert.Equal(Names, form.Offered);
        // Number and date inputs are parsed the culture-free way: each sends its name under __Invariant, so an Arabic visitor's
        // decimals and dates read the same as an English visitor's.
        Assert.Equal(Invariant, form.Fields.Where(p => p.Key == "__Invariant").Select(p => p.Value).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Saving_the_rendered_form_keeps_every_value_it_shows()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-form-roundtrip"));
        var entered = AdvisorResultsPinTests.ChecklistEntries();
        foreach (var (name, value) in AdvisorResultsPinTests.RouteEntries())
            entered.TryAdd(name, value);
        entered["Account.GovernorName"] = "Round Trip";
        entered["Account.Heroes"] = "Amadeus 60 ★5";
        entered["Account.MarchSpeed"] = "12.5";
        Assert.Equal(HttpStatusCode.Redirect, (await AdvisorResultsPinTests.SaveAsync(player, entered)).StatusCode);

        var first = RenderedForm.One(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync(), "/advisor");
        foreach (var (name, value) in entered)
            Assert.True(
                first.Fields.Any(p => p.Key == name && Same(name, p.Value, value)),
                $"{name} should read back as {value}, the page sends {string.Join(", ", first.Fields.Where(p => p.Key == name).Select(p => p.Value))}"
            );

        // Posting the page as it stands changes nothing: the second render sends exactly what the first did.
        Assert.Equal(
            HttpStatusCode.Redirect,
            (await AdvisorResultsPinTests.SaveAsync(player, new Dictionary<string, string>())).StatusCode
        );
        var second = RenderedForm.One(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync(), "/advisor");
        Assert.Equal(Without(first.Fields), Without(second.Fields));
    }

    [Fact]
    public async Task The_refresh_button_asks_for_a_governor_id_and_the_save_buttons_post_the_same_form()
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-form-buttons"));
        var html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        var form = Regex.Match(html, "<form\\b[^>]*action=\"/advisor\"[^>]*>(.*?)</form>", RegexOptions.Singleline).Groups[1].Value;
        var buttons = Regex.Matches(form, "<button\\b([^>]*)>").Select(m => m.Groups[1].Value).ToList();

        // One button refreshes from the game data; every other button is a plain save of the same form.
        Assert.Single(buttons, b => b.Contains("name=\"refreshProfile\"") && b.Contains("value=\"true\""));
        Assert.All(buttons, b => Assert.Contains("type=\"submit\"", b));
        Assert.Contains(buttons, b => !b.Contains("name="));

        var refreshed = await AdvisorResultsPinTests.SaveAsync(
            player,
            new Dictionary<string, string> { ["Account.GovernorId"] = "" },
            new KeyValuePair<string, string>("refreshProfile", "true")
        );
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Contains("Enter a valid in-game Governor ID to refresh.", await refreshed.Content.ReadAsStringAsync());
    }

    /// <summary>A select sends an enum by its number; the entries name it.</summary>
    private static bool Same(string name, string sent, string entered) =>
        AdvisorResultsPinTests.AsBrowserSends(sent) == entered
        || (int.TryParse(sent, out var n) && EnumType(name) is { } type && Enum.GetName(type, n) == entered)
        || (DateTime.TryParse(sent, out var a) && DateTime.TryParse(entered, out var b) && a == b)
        || (decimal.TryParse(sent, out var x) && decimal.TryParse(entered, out var y) && x == y);

    private static Type? EnumType(string name) =>
        name switch
        {
            "Account.Priority" => typeof(Kingshot_Utils.Features.Advisor.AdvisorPriority),
            "Account.ScoringActivity" => typeof(Kingshot_Utils.Features.Advisor.AdvisorActivity),
            "Account.UpgradeGoal.Target" => typeof(Kingshot_Utils.Features.Advisor.AdvisorGoalTarget),
            "Account.Promotion.TroopType" or "Account.UpgradeGoal.TroopType" => typeof(Kingshot_Utils.Features.Advisor.AdvisorTroopType),
            _ => null,
        };

    private static List<KeyValuePair<string, string>> Without(IReadOnlyList<KeyValuePair<string, string>> fields) =>
        fields.Where(p => p.Key != "__RequestVerificationToken").ToList();
}
