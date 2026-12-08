using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Features.Sensitive;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Sensitive;

public class SensitiveDataTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static long Secs(TimeSpan ahead) => Now.Add(ahead).ToUnixTimeSeconds();

    private static PlayerBaseDto Player(long? shield = null, long? burn = null) =>
        new() { GovernorId = 1, X = 470, Y = 502, ShieldEndtime = shield, BurnEndtime = burn };

    private static SensitiveData Service(params string[] allowed) => new(new Access(allowed), null);

    [Fact]
    public void Seconds_and_milliseconds_are_told_apart_by_magnitude()
    {
        var end = Now.AddHours(5);
        Assert.Equal(end, ShieldTimes.EndOf(end.ToUnixTimeSeconds(), Now, 30));
        Assert.Equal(end, ShieldTimes.EndOf(end.ToUnixTimeMilliseconds(), Now, 30));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void No_value_zero_or_negative_means_none(long? raw) => Assert.Null(ShieldTimes.EndOf(raw, Now, 30));

    [Fact]
    public void A_past_time_is_none_and_a_time_beyond_the_cap_is_bad_data()
    {
        Assert.Null(ShieldTimes.EndOf(Secs(TimeSpan.FromMinutes(-1)), Now, 30));
        Assert.Null(ShieldTimes.EndOf(Now.ToUnixTimeSeconds(), Now, 30)); // ends right now: not active
        Assert.NotNull(ShieldTimes.EndOf(Secs(TimeSpan.FromDays(29)), Now, 30));
        Assert.Null(ShieldTimes.EndOf(Secs(TimeSpan.FromDays(31)), Now, 30));
        Assert.NotNull(ShieldTimes.EndOf(Secs(TimeSpan.FromDays(31)), Now, 60)); // the cap is the admin's setting
    }

    [Fact]
    public void A_value_too_large_to_be_a_date_is_ignored_not_thrown()
    {
        Assert.Null(ShieldTimes.EndOf(long.MaxValue, Now, 30));
        Assert.Null(ShieldTimes.EndOf(Now.ToUnixTimeSeconds() * 1000 * 1000, Now, 30));
    }

    [Fact]
    public void Redact_removes_only_what_is_not_granted()
    {
        var s = Service();
        var p = Player(Secs(TimeSpan.FromHours(1)), Secs(TimeSpan.FromHours(2)));

        var none = s.Redact(p, SensitiveGrants.None);
        Assert.Equal((null, null, null, null), (none.X, none.Y, none.ShieldEndtime, none.BurnEndtime));

        var location = s.Redact(p, new SensitiveGrants(true, false));
        Assert.Equal((470, 502), (location.X, location.Y));
        Assert.Null(location.ShieldEndtime);
        Assert.Null(location.BurnEndtime);

        var shield = s.Redact(p, new SensitiveGrants(false, true));
        Assert.Null(shield.X);
        Assert.Equal(p.ShieldEndtime, shield.ShieldEndtime);
        Assert.Equal(p.BurnEndtime, shield.BurnEndtime);

        Assert.Equal(p, s.Redact(p, SensitiveGrants.All));
    }

    [Fact]
    public void Redacting_an_envelope_leaves_everything_else_alone()
    {
        var dto = new PlayerDto { Uid = 9, Player = Player(Secs(TimeSpan.FromHours(1))) };
        var redacted = Service().Redact(dto, SensitiveGrants.None);
        Assert.Equal(9, redacted.Uid);
        Assert.Null(redacted.Player!.X);
        Assert.Null(redacted.Player.ShieldEndtime);
        Assert.Equal(1, redacted.Player.GovernorId);
    }

    [Fact]
    public void ShieldOf_is_null_when_not_granted_even_with_an_active_shield()
    {
        var p = Player(Secs(TimeSpan.FromHours(1)));
        Assert.Null(Service().ShieldOf(p, new SensitiveGrants(true, false), Now));
    }

    [Fact]
    public void ShieldOf_reads_shield_then_burn_then_none()
    {
        var s = Service();
        var g = SensitiveGrants.All;
        var shield = s.ShieldOf(Player(Secs(TimeSpan.FromHours(3))), g, Now)!;
        Assert.Equal(ShieldKind.Shield, shield.Kind);
        Assert.Equal(Now.AddHours(3), shield.EndsUtc);

        var burn = s.ShieldOf(Player(null, Secs(TimeSpan.FromHours(1))), g, Now)!;
        Assert.Equal(ShieldKind.Burn, burn.Kind);

        // Both look active: a shield stops attacks, so it wins.
        Assert.Equal(ShieldKind.Shield, s.ShieldOf(Player(Secs(TimeSpan.FromHours(1)), Secs(TimeSpan.FromHours(2))), g, Now)!.Kind);

        // An expired shield with a live burn shows the burn; garbage shows none.
        Assert.Equal(ShieldKind.Burn, s.ShieldOf(Player(Secs(TimeSpan.FromHours(-1)), Secs(TimeSpan.FromHours(2))), g, Now)!.Kind);
        var none = s.ShieldOf(Player(Secs(TimeSpan.FromDays(400))), g, Now)!;
        Assert.Equal(ShieldKind.None, none.Kind);
        Assert.Null(none.EndsUtc);
    }

    [Fact]
    public void A_shield_is_fresh_only_when_the_copy_time_is_known_and_within_the_limit()
    {
        var s = Service();
        var p = Player(Secs(TimeSpan.FromHours(3)));
        // Default limit: 60 minutes.
        Assert.True(s.ShieldOf(p, SensitiveGrants.All, Now, Now.AddMinutes(-59))!.IsFresh(Now));
        Assert.False(s.ShieldOf(p, SensitiveGrants.All, Now, Now.AddMinutes(-61))!.IsFresh(Now));
        Assert.False(s.ShieldOf(p, SensitiveGrants.All, Now, null)!.IsFresh(Now));
    }

    [Fact]
    public void Limits_come_from_the_admin_settings()
    {
        var settings = new Settings(new SiteSettings { SensitiveShieldMaxAgeMinutes = 10, SensitiveMaxFutureDays = 2 });
        var s = new SensitiveData(new Access(), settings);
        var near = s.ShieldOf(Player(Secs(TimeSpan.FromHours(3))), SensitiveGrants.All, Now, Now.AddMinutes(-11))!;
        Assert.Equal(ShieldKind.Shield, near.Kind);
        Assert.False(near.IsFresh(Now));
        Assert.Equal(ShieldKind.None, s.ShieldOf(Player(Secs(TimeSpan.FromDays(3))), SensitiveGrants.All, Now)!.Kind);
    }

    [Fact]
    public async Task Grants_use_the_location_key_and_the_surface_key_separately()
    {
        var onlyShield = await Service("player.shield-burn").GrantsAsync("player.shield-burn");
        Assert.Equal(new SensitiveGrants(false, true), onlyShield);

        var onlyLocation = await Service("player.location").GrantsAsync("kvk.shield-status");
        Assert.Equal(new SensitiveGrants(true, false), onlyLocation);

        // Three keys, so a tier can unlock one surface without the others.
        var alliance = await Service("alliance.shield-burn").GrantsAsync("player.shield-burn");
        Assert.Equal(SensitiveGrants.None, alliance);
    }

    [Fact]
    public async Task Grants_refuse_a_key_that_is_not_a_shield_key_and_default_to_none_without_access()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service().GrantsAsync("player.lookup"));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().GrantsAsync("player.location"));
        Assert.Equal(SensitiveGrants.None, await new SensitiveData().GrantsAsync("player.shield-burn"));
    }

    [Fact]
    public void The_three_shield_keys_exist_in_the_catalog_with_that_sensitivity()
    {
        foreach (var key in new[] { "player.shield-burn", "alliance.shield-burn", "kvk.shield-status" })
            Assert.True(SensitiveData.IsShieldBurnKey(key), key);
        Assert.False(SensitiveData.IsShieldBurnKey("player.location"));
    }

    [Fact]
    public void Public_player_always_drops_every_sensitive_field()
    {
        var p = PublicPlayer.From(Player(Secs(TimeSpan.FromHours(1)), Secs(TimeSpan.FromHours(1))));
        Assert.Equal((null, null, null, null), (p.X, p.Y, p.ShieldEndtime, p.BurnEndtime));
        Assert.Equal(1, p.GovernorId);
        var dto = PublicPlayer.From(new PlayerDto { Player = Player(1, 1) });
        Assert.Null(dto.Player!.ShieldEndtime);
    }

    [Fact]
    public void The_settings_form_accepts_both_limits_in_range_and_an_older_post_without_them()
    {
        Assert.True(Form(60, 30).IsValid);
        Assert.True(Form(null, null).IsValid);
        Assert.False(Form(0, 30).IsValid);
        Assert.False(Form(1441, 30).IsValid);
        Assert.False(Form(60, 0).IsValid);
        Assert.False(Form(60, 366).IsValid);
    }

    private static MeSettingsForm Form(int? age, int? future) =>
        new()
        {
            MeOfficerMinRank = 4,
            MeStaleHours = 72,
            MeCacheSeconds = 60,
            MeDefaultTimeZone = "UTC",
            MeOfficerMethods = ["claim"],
            SensitiveShieldMaxAgeMinutes = age,
            SensitiveMaxFutureDays = future,
        };

    // ----- Architecture: the sensitive fields have one door ---------------------------------------------------

    /// <summary>Only these types may take <see cref="ISensitiveData"/>: pages built for a signed-in or anonymous visitor, with a user context.</summary>
    private static readonly string[] Consumers =
    [
        "Kingshot_Utils.Features.Players.Controllers.PlayersController",
        "Kingshot_Utils.Features.Players.PlayerService",
        "Kingshot_Utils.Features.Advisor.Controllers.AdvisorController",
        "Kingshot_Utils.Features.Kvk.Dossier.KvkDossierService", // S5-c: the dossier's shield column and who to hit, for the visitor
    ];

    [Fact]
    public void Only_user_context_builders_can_take_ISensitiveData()
    {
        var takers = typeof(ISensitiveData).Assembly
            .GetTypes()
            .Where(t => t != typeof(SensitiveData) && t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(ISensitiveData))))
            .Select(t => t.FullName!)
            .Order()
            .ToList();
        Assert.Equal(Consumers.Order(), takers);
    }

    [Fact]
    public void Shield_burn_and_location_fields_are_read_only_inside_the_sensitive_door_and_known_builders()
    {
        var app = Infrastructure.RepoPaths.AppRoot();
        string[] allowed =
        [
            "MightPulse/Dtos/PlayerDto.cs",
            "MightPulse/Site/SiteMapper.cs",
            "Features/Sensitive/SensitiveData.cs",
        ];
        var raw = new Regex(@"\b(ShieldEndtime|BurnEndtime)\b");
        var offenders = Directory
            .EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".cshtml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => Path.GetRelativePath(app, f).Replace('\\', '/'))
            .Where(rel => !allowed.Contains(rel) && raw.IsMatch(File.ReadAllText(Path.Combine(app, rel))))
            .ToList();
        Assert.Empty(offenders);
    }

    private sealed class Access(params string[] allowed) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(allowed.Contains(featureKey) ? new FeatureGate.Allowed() : new FeatureGate.Hidden());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(allowed.Contains(featureKey));
    }

    private sealed class Settings(SiteSettings value) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(value);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;

        public SiteSettings? Peek() => value;
    }
}
