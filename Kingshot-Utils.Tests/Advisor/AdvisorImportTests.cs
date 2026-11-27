using System.Text.Json;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorImportTests
{
    [Fact]
    public void RefreshUpdatesReportedStatsAndPreservesManualInputs()
    {
        var account = new AdvisorAccount { Range = 24, Bread = 100, Heroes = "Manual roster", Gear = "Private gear", Kills = 123 };
        account.Troops[7].Infantry = 21_899;
        var profile = new PlayerDto
        {
            Player = new() { Kid = 2585, Power = 13_705_794, TownCenterLevel = 25, Alliance = new() { Abbr = "REX" } },
            Heroes = [new HeroDto { Name = "Howard", Level = 62 }],
            GovGear = new() { Hidden = true },
        };

        AdvisorImport.Apply(account, profile);

        Assert.Equal(2585, account.Kingdom);
        Assert.Equal(25, account.TownCenter);
        Assert.Equal("REX", account.AllianceTag);
        Assert.Contains("Howard", account.TrackedHeroes);
        Assert.Null(account.TrackedGovernorGear);
        Assert.Equal(123, account.Kills);
        Assert.Equal(24, account.Range);
        Assert.Equal(100, account.Bread);
        Assert.Equal(21_899, account.Troops[7].Infantry);
        Assert.Equal("Manual roster", account.Heroes);
        Assert.Equal("Private gear", account.Gear);
    }

    [Theory]
    [InlineData(RefreshService.ApiPending, false, null)]
    [InlineData(RefreshService.Ok, true, null)]
    [InlineData(RefreshService.Ok, false, false)]
    public void DoesNotImportSnapshotsThatAreStillUpdating(string outcome, bool queued, bool? fresh)
    {
        var profile = new PlayerDto { Fresh = fresh, Player = new() { TownCenterLevel = 24 } };
        var result = new MightPulseResult<PlayerDto>(MightPulseStatus.Ok, profile, UpdateQueued: queued);
        Assert.Null(AdvisorImport.CurrentProfile(result, outcome));
    }

    [Fact]
    public void PreviouslySavedAccountsKeepTheirDataAndNewFieldsStartBlank()
    {
        var account = JsonSerializer.Deserialize<AdvisorAccount>("""{"TownCenter":24,"Wood":2870000}""")!;
        Assert.Equal(24, account.TownCenter);
        Assert.Equal(2_870_000, account.Wood);
        Assert.Null(account.TrainingCapacity);
        Assert.Equal(11, account.Troops.Length);
    }
}
