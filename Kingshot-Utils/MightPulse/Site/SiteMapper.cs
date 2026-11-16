using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Site;

/// <summary>
/// Maps the JSON behind MightPulse's public website (recorded 2026-11-16, see <c>Fixtures/site_*.json</c>) onto the API's
/// DTOs, so a site answer is stored and shown exactly like an API answer. Every method returns null for anything it
/// cannot read (HTML, a changed shape, a missing required field) and never throws: a null makes the caller use the API.
/// </summary>
public static class SiteMapper
{
    private static readonly string[] PlayerIncludes = ["base", "gov_gear", "heroes", "ranks"];
    private static readonly string[] AllianceIncludes = ["info", "roster"];
    private static readonly string[] DayNames = ["I", "II", "III", "IV", "V", "VI", "VII"];

    /// <summary><c>GET /api/players/{uid}</c>. Requires governor id, nickname and kingdom.</summary>
    public static PlayerDto? Player(string json)
    {
        if (Root(json) is not { } p)
            return null;
        var governorId = Long(p, "governor_id") ?? Long(p, "fid");
        var nick = Str(p, "nick_name");
        var kid = Long(p, "kid");
        if (governorId is not > 0 || string.IsNullOrWhiteSpace(nick) || kid is null)
            return null;

        var uid = Long(p, "uid");
        var alliance = p["alliance"] as JsonObject;
        var basePlayer = new PlayerBaseDto
        {
            Uid = uid,
            GovernorId = governorId,
            Fid = governorId,
            NickName = nick,
            Kid = kid,
            Power = Long(p, "power"),
            TownCenterLevel = Int(p, "town_center_level") ?? Int(p, "stove_lv"),
            Vip = Int(p, "vip_level"),
            X = Int(p, "x"),
            Y = Int(p, "y"),
            Kills = Long(p, "kills"),
            Office = Int(p, "office"),
            AvatarUrl = Str(p, "avatar_url"),
            Alliance = Long(p, "aid") is > 0
                ? new PlayerAllianceDto
                {
                    Aid = Long(p, "aid"),
                    Abbr = Str(alliance, "abbr") ?? Str(p, "alliance_abbr"),
                    Name = Str(alliance, "name") ?? Str(p, "alliance_name"),
                    Rank = Int(p, "alliance_rank"),
                    RankLabel = Str(p, "alliance_rank_label"),
                    Power = Long(alliance, "power"),
                    Count = Int(alliance, "count"),
                    FlagUrl = Str(alliance, "flag_url") ?? Str(p, "alliance_flag_url"),
                    LeaderName = Str(alliance, "leader_name"),
                }
                : null,
            ShieldEndtime = Long(p, "shield_endtime"),
            BurnEndtime = Long(p, "burn_endtime"),
            Language = Str(p, "language"),
        };

        return new PlayerDto
        {
            Ok = true,
            Fresh = false,
            CachedAt = Double(p, "detail_updated_at") ?? Double(p, "stats_updated_at"),
            Uid = uid,
            GovernorId = governorId,
            IdType = "governor_id",
            Include = PlayerIncludes,
            Player = basePlayer,
            Heroes = (p["heroes"] as JsonArray)?.OfType<JsonObject>().Select(Hero).ToList(),
            Ranks = new PlayerRanksDto
            {
                Power = basePlayer.Power,
                PowerRank = Int(p, "power_rank"),
                Kills = basePlayer.Kills,
                KillsRank = Int(p, "kills_rank"),
                TownCenterLevel = basePlayer.TownCenterLevel,
                TownCenterRank = Int(p, "stove_rank"),
                MigrantScore = Long(p, "migrant_score"),
                MigrantRank = Int(p, "migrant_rank"),
                MysticTrial = Long(p, "mystic_trial"),
                MysticRank = Int(p, "mystic_rank"),
                Leaderboards = Deserialize<List<PlayerLeaderboardEntryDto>>(p["leaderboards"]),
            },
            GovGear = GovGear(p),
        };
    }

    /// <summary>When the site last read the player's profile (its heroes, gear and ranks).</summary>
    public static DateTimeOffset? PlayerDataTime(string json) =>
        Root(json) is { } p ? Time(Double(p, "detail_updated_at") ?? Double(p, "stats_updated_at")) : null;

    /// <summary>
    /// <c>GET /api/search?q={governorId}</c>: the site's own uid for exactly that governor id, or null. The search also
    /// matches names, so only a result whose fid equals the id counts.
    /// </summary>
    public static long? SearchUid(string json, string governorId)
    {
        if (
            Root(json)?["results"] is not JsonArray results
            || !long.TryParse(governorId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        )
            return null;
        return results.OfType<JsonObject>().Where(r => Long(r, "fid") == id).Select(r => Long(r, "uid")).FirstOrDefault(u => u is > 0);
    }

    /// <summary><c>GET /api/alliances/lookup?kid=&amp;slug=</c>. Requires the alliance's id, tag and kingdom.</summary>
    public static AllianceDto? Alliance(string json)
    {
        if (Root(json) is not { } root || root["alliance"] is not JsonObject a)
            return null;
        var aid = Long(a, "aid") ?? Long(root, "aid");
        var abbr = Str(a, "abbr");
        var kid = Long(a, "kid");
        if (aid is not > 0 || string.IsNullOrWhiteSpace(abbr) || kid is null)
            return null;

        var members = (root["members"] as JsonArray)?.OfType<JsonObject>().Select(Member).ToList();
        var leaderUid = Long(a, "leader_uid");
        return new AllianceDto
        {
            Ok = true,
            Fresh = false,
            CachedAt = Double(a, "updated_at"),
            Aid = aid,
            Kid = kid,
            Tag = abbr,
            Include = AllianceIncludes,
            Info = new AllianceInfoDto
            {
                Aid = aid,
                Name = Str(a, "name"),
                Abbr = abbr,
                Kid = kid,
                Power = Long(a, "power"),
                Count = Int(a, "count"),
                LeaderName = Str(a, "leader_name"),
                LeaderUid = leaderUid,
                LeaderGovernorId = members?.FirstOrDefault(m => leaderUid is not null && m.Uid == leaderUid)?.GovernorId,
                FlagUrl = Str(a, "flag_url"),
                PowerRank = Int(a, "power_rank"),
                Permalink = Str(a, "permalink") ?? Str(root, "permalink"),
            },
            Members = members,
            MemberCount = Int(root, "member_count") ?? members?.Count,
        };
    }

    /// <summary>When the site last read the alliance.</summary>
    public static DateTimeOffset? AllianceDataTime(string json) =>
        Root(json)?["alliance"] is JsonObject a ? Time(Double(a, "updated_at")) : null;

    /// <summary><c>GET /api/kvk/scores/{kid}</c>, in the API's wording ("Ended", day names I–V). Requires the kingdom.</summary>
    public static KvkScoresDto? KvkScores(string json)
    {
        if (Root(json) is not { } k || Long(k, "kid") is not { } kid)
            return null;
        var days = (k["days"] as JsonArray)
            ?.OfType<JsonObject>()
            .Select(d =>
            {
                var day = Int(d, "day");
                return new KvkDayScoreDto
                {
                    Day = day,
                    Name = day is >= 1 and <= 7 ? DayNames[day.Value - 1] : day?.ToString(CultureInfo.InvariantCulture),
                    Status = DayStatus(Str(d, "status")),
                    KingdomScore = Long(d, "home_score"),
                    OpponentScore = Long(d, "away_score"),
                    BeginTs = Long(d, "begin_ts"),
                    EndTs = Long(d, "end_ts"),
                };
            })
            .ToList();
        return new KvkScoresDto
        {
            Ok = true,
            Season = Int(k, "season"),
            Stage = Str(k, "stage_name"),
            Kingdom = kid,
            Opponent = Long(k, "opponent"),
            Score = Long(k, "score"),
            OpponentScore = Long(k, "opp_score"),
            UpdatedAt =
                Str(k, "updated_at") is { } u && DateTimeOffset.TryParse(u, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                    ? t
                    : null,
            Days = days,
        };
    }

    /// <summary>The site's day status ("done", "live") in the API's words, which the KvK pages read.</summary>
    public static string DayStatus(string? site) =>
        (site ?? "").Trim().ToLowerInvariant() switch
        {
            "done" or "ended" or "finished" or "complete" or "completed" => "Ended",
            "live" or "active" or "current" or "running" or "in progress" or "in_progress" => "In progress",
            _ => "Upcoming",
        };

    private static HeroDto Hero(JsonObject h)
    {
        var tiles = (h["gear_tiles"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var exclusive = tiles.FirstOrDefault(t => Bool(t, "exclusive") == true);
        return new HeroDto
        {
            Id = Long(h, "id"),
            Name = Str(h, "name"),
            Level = Int(h, "hero_level") ?? Int(h, "lv"),
            Star = Int(h, "star_raw") ?? Int(h, "star"),
            Stars = Int(h, "stars"),
            StarLabel = Str(h, "star_label"),
            Quality = Int(h, "quality"),
            Icon = Str(h, "icon"),
            Position = Int(h, "pos"),
            SkillLevels = Deserialize<List<HeroSkillDto>>(h["skill_levels"]),
            ExclusiveGearLevel = Int(h, "exclusive_gear_level"),
            ExclusiveGear = exclusive is null
                ? null
                : new HeroExclusiveGearDto
                {
                    Id = Long(exclusive, "eid"),
                    Name = Str(exclusive, "name"),
                    Level = Int(exclusive, "gear_level"),
                    Slot = "Exclusive",
                },
            Gear = tiles
                .Where(t => Bool(t, "exclusive") != true)
                .Select(t => new HeroGearDto
                {
                    Eid = Long(t, "eid"),
                    Sid = Int(t, "sid"),
                    Slot = Str(t, "slot"),
                    Name = Str(t, "name"),
                    EnhancementLevel = Int(t, "slv"),
                    RefineLevel = Int(t, "refine_level") ?? Int(t, "rlv"),
                    GearLevel = Int(t, "gear_level"),
                    Quality = Int(t, "quality"),
                    QualityKey = Str(t, "quality_key"),
                    QualityLabel = Str(t, "quality_label"),
                    Red = Bool(t, "red"),
                    Troop = Int(t, "troop"),
                    TroopLabel = Str(t, "troop_label"),
                })
                .ToList(),
        };
    }

    private static RosterMemberDto Member(JsonObject m)
    {
        var governorId = Long(m, "governor_id") ?? Long(m, "fid");
        return new RosterMemberDto
        {
            Uid = Long(m, "uid"),
            GovernorId = governorId,
            Fid = governorId,
            NickName = Str(m, "nick_name"),
            Power = Long(m, "power"),
            TownCenterLevel = Int(m, "town_center_level") ?? Int(m, "stove_lv"),
            Kills = Long(m, "kills"),
            AllianceRank = Int(m, "alliance_rank"),
            AllianceRankLabel = Str(m, "alliance_rank_label"),
            Kid = Long(m, "kid"),
            AvatarUrl = Str(m, "avatar_url"),
        };
    }

    private static GovGearDto GovGear(JsonObject p)
    {
        var items = (p["lords_gear"] as JsonArray)?.Select(n => JsonSerializer.SerializeToElement(n)).ToList() ?? [];
        return new GovGearDto
        {
            Hidden = Bool(p, "lords_gear_privacy") == true,
            Message = Str(p, "lords_gear_message"),
            Items = items,
        };
    }

    private static JsonObject? Root(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static T? Deserialize<T>(JsonNode? node)
        where T : class
    {
        if (node is null)
            return null;
        try
        {
            return node.Deserialize<T>(MightPulseJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTimeOffset? Time(double? unixSeconds) =>
        unixSeconds is { } s and > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)(s * 1000)) : null;

    private static JsonValue? Value(JsonObject? o, string name) => o?[name] as JsonValue;

    private static string? Str(JsonObject? o, string name) => Value(o, name) is { } v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool? Bool(JsonObject? o, string name) => Value(o, name) is { } v && v.TryGetValue<bool>(out var b) ? b : null;

    private static double? Double(JsonObject? o, string name)
    {
        if (Value(o, name) is not { } v)
            return null;
        if (v.TryGetValue<double>(out var d))
            return d;
        return v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : null;
    }

    private static long? Long(JsonObject? o, string name) => Double(o, name) is { } d ? (long)d : null;

    private static int? Int(JsonObject? o, string name) => Double(o, name) is { } d and >= int.MinValue and <= int.MaxValue ? (int)d : null;
}
