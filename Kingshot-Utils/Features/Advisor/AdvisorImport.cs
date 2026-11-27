using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Advisor;

internal static class AdvisorImport
{
    internal static PlayerDto? CurrentProfile(MightPulseResult<PlayerDto> result, string outcome) =>
        outcome is not (RefreshService.ApiPending or RefreshService.NotFound)
            && result is { IsOk: true, IsStale: false, UpdateQueued: false, Value: { Fresh: not false, Player: not null } profile }
            ? profile
            : null;

    internal static void Apply(AdvisorAccount account, PlayerDto profile)
    {
        if (profile.Player is not { } player)
            return;

        account.GovernorName = TextOrExisting(player.NickName, account.GovernorName, 80);
        account.Power = player.Power ?? account.Power;
        account.Kills = player.Kills ?? account.Kills;
        account.Vip = player.Vip ?? account.Vip;
        account.TownCenter = player.TownCenterLevel is >= 1 and <= 30 ? player.TownCenterLevel : account.TownCenter;
        account.Kingdom = player.Kid is > 0 and <= 100_000 ? (int)player.Kid.Value : account.Kingdom;
        account.MapX = player.X ?? account.MapX;
        account.MapY = player.Y ?? account.MapY;
        account.PreferredLanguage = TextOrExisting(player.Language, account.PreferredLanguage, 120);
        account.GovernorOffice = player.Office?.ToString(CultureInfo.InvariantCulture) ?? account.GovernorOffice;
        account.AllianceTag = TextOrExisting(player.Alliance?.Abbr, account.AllianceTag, 120);
        account.AllianceName = TextOrExisting(player.Alliance?.Name, account.AllianceName, 120);
        account.AllianceRank = player.Alliance?.Rank ?? account.AllianceRank;
        account.PowerRank = profile.Ranks?.PowerRank ?? account.PowerRank;
        account.KillsRank = profile.Ranks?.KillsRank ?? account.KillsRank;
        account.TownCenterRank = profile.Ranks?.TownCenterRank ?? account.TownCenterRank;
        if (profile.Ranks?.MysticTrial is >= 0 and <= int.MaxValue and var stage)
            account.MysticTrialsStage = (int)stage;
        if (profile.Ranks?.MigrantScore is >= 0 and <= int.MaxValue and var score)
            account.MigrantScore = (int)score;

        if (profile.Heroes is { Count: > 0 } heroes)
            account.TrackedHeroes = TextOrExisting(string.Join(Environment.NewLine, heroes.Select(HeroLine)), account.TrackedHeroes, 12_000);

        if (profile.GovGear is { Hidden: false, Items.Count: > 0 } gear)
            account.TrackedGovernorGear = TextOrExisting(JsonSerializer.Serialize(gear.Items), account.TrackedGovernorGear, 12_000);
    }

    private static string HeroLine(HeroDto hero)
    {
        var name = hero.Name ?? hero.Id?.ToString(CultureInfo.InvariantCulture) ?? "Hero";
        var gear = hero.Gear?.Select(item => $"{item.Name ?? item.Slot} (Lv {item.EnhancementLevel})") ?? [];
        var skills = hero.SkillLevels?.Select(skill => $"{skill.Id}: {skill.Level}") ?? [];
        return $"{name} | Lv {hero.Level} | Stars {hero.StarLabel ?? hero.Stars?.ToString(CultureInfo.InvariantCulture)}"
            + $" | Gear: {string.Join(", ", gear)} | Skills: {string.Join(", ", skills)}";
    }

    private static string? TextOrExisting(string? value, string? existing, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength ? value : existing;
}
