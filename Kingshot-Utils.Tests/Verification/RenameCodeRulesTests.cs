using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Features.Verification;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Verification;

/// <summary>The pure parts of the rename check (no database): code, comparison, what an answer means, the settings and the quota line.</summary>
public class RenameCodeRulesTests
{
    private static readonly DateTime Created = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void A_new_code_has_the_asked_length_and_only_unmistakable_characters(int length)
    {
        for (var i = 0; i < 200; i++)
        {
            var code = RenameCodeRules.NewCode(length);
            Assert.Equal(length, code.Length);
            Assert.All(code, c => Assert.Contains(c, GovernorClaimStore.CodeAlphabet));
            Assert.DoesNotContain(code, c => "0O1IL".Contains(c));
        }
    }

    [Theory]
    [InlineData("Raven K7M2", "K7M2", true)]
    [InlineData("raven k7m2", "K7M2", true)]
    [InlineData("Raven K7-M2", "K7M2", true)]
    [InlineData("K 7 M 2 Raven", "K7M2", true)]
    [InlineData("Raven ｋ７ｍ２", "K7M2", true)] // full-width letters and digits are the same after NFKC
    [InlineData("Raven K7M", "K7M2", false)]
    [InlineData("Raven", "K7M2", false)]
    [InlineData("", "K7M2", false)]
    [InlineData(null, "K7M2", false)]
    [InlineData("Raven", "", false)]
    public void A_name_holds_a_code_after_normalising_both(string? name, string code, bool expected) =>
        Assert.Equal(expected, RenameCodeRules.NameHoldsCode(name, code));

    [Fact]
    public void Normalise_drops_separators_and_upper_cases()
    {
        Assert.Equal("RAVENK7M2", RenameCodeRules.Normalise("Raven · k7_m2!"));
        Assert.Equal("", RenameCodeRules.Normalise(null));
        // Arabic letters are kept (a name may be Arabic); only separators go.
        Assert.Equal("الصقرK7M2", RenameCodeRules.Normalise("الصقر K7M2"));
    }

    [Fact]
    public void Judge_passes_only_for_the_right_player_with_the_code_in_the_name()
    {
        Assert.Null(RenameCodeRules.Judge(MightPulseStatus.Ok, true, "Raven K7M2", "K7M2", true, Created, Created, out var passed));
        Assert.True(passed);
        Assert.Equal(AttemptResults.NotFound, RenameCodeRules.Judge(MightPulseStatus.Ok, false, "Raven K7M2", "K7M2", true, Created, Created, out passed));
        Assert.False(passed);
    }

    [Fact]
    public void Judge_tells_old_data_from_a_missing_code()
    {
        // Data cached before the code existed cannot hold it: "not fresh", so the page tries again.
        Assert.Equal(AttemptResults.NotFresh, RenameCodeRules.Judge(MightPulseStatus.Ok, true, "Raven", "K7M2", false, Created.AddMinutes(-5), Created, out _));
        // Fresh data without the code, or old data cached after the code was issued: "name missing".
        Assert.Equal(AttemptResults.NameMissing, RenameCodeRules.Judge(MightPulseStatus.Ok, true, "Raven", "K7M2", true, Created.AddMinutes(-5), Created, out _));
        Assert.Equal(AttemptResults.NameMissing, RenameCodeRules.Judge(MightPulseStatus.Ok, true, "Raven", "K7M2", false, Created.AddMinutes(1), Created, out _));
    }

    [Theory]
    [InlineData(MightPulseStatus.NotFound, AttemptResults.NotFound)]
    [InlineData(MightPulseStatus.Unavailable, AttemptResults.ApiDown)]
    [InlineData(MightPulseStatus.QuotaExhausted, AttemptResults.ApiDown)]
    [InlineData(MightPulseStatus.Pending, AttemptResults.ApiDown)]
    [InlineData(MightPulseStatus.Forbidden, AttemptResults.ApiDown)]
    public void Judge_maps_a_failed_read(MightPulseStatus status, string expected)
    {
        Assert.Equal(expected, RenameCodeRules.Judge(status, false, null, "K7M2", null, null, Created, out var passed));
        Assert.False(passed);
    }

    [Fact]
    public void Minutes_until_rounds_up_and_is_at_least_one()
    {
        Assert.Equal(1, RenameCodeRules.MinutesUntil(Created, Created.AddMinutes(5)));
        Assert.Equal(2, RenameCodeRules.MinutesUntil(Created.AddSeconds(61), Created));
        Assert.Equal(60, RenameCodeRules.MinutesUntil(Created.AddHours(1), Created));
    }

    [Fact]
    public void The_verify_settings_are_in_the_catalog_with_the_spec_defaults()
    {
        T Default<T>(string key) => (T)SettingsCatalog.Find(key).Default;
        Assert.True(Default<bool>("verify.enabled"));
        Assert.True(Default<bool>("verify.rename.enabled"));
        Assert.Equal(4, Default<int>("verify.rename.code_length"));
        Assert.Equal(30, Default<int>("verify.rename.ttl_minutes"));
        Assert.Equal(6, Default<int>("verify.rename.max_checks"));
        Assert.Equal(20, Default<int>("verify.rename.poll_seconds"));
        Assert.Equal(12, Default<int>("verify.rename.checks_per_hour"));
        Assert.Equal(5, Default<int>("verify.attempts_per_day"));
        Assert.Equal("queue", Default<string>("verify.rename.claim_over_verified"));
        Assert.True(Default<bool>("verify.rename.auto_approve_claims"));
        Assert.Equal(40, Default<int>("verify.rename.plan_attempts_per_day"));
        Assert.Equal(2m, Default<decimal>("verify.rename.charged_per_attempt"));
        Assert.Equal(30, Default<int>("verify.attempt.keep_days"));
        Assert.Equal(5, Default<int>("verify.sweep.interval_minutes"));
        Assert.All(SettingsCatalog.All.Where(d => d.Key.StartsWith("verify.", StringComparison.Ordinal)), d => Assert.Equal(VerifySettings.Group, d.Group));
    }

    [Fact]
    public void The_steps_setting_accepts_only_an_object_of_language_texts()
    {
        var def = SettingsCatalog.Find("verify.help.rename_steps");
        Assert.Null(SettingValues.Parse(def, "{}").Error);
        Assert.Null(SettingValues.Parse(def, "{\"en\":\"a\\nb\",\"ar\":\"c\"}").Error);
        Assert.NotNull(SettingValues.Parse(def, "[]").Error);
        Assert.NotNull(SettingValues.Parse(def, "{\"en\":5}").Error);
        Assert.NotNull(SettingValues.Parse(def, "{\"en\":\"" + new string('x', 1001) + "\"}").Error);
    }

    [Fact]
    public void Steps_text_follows_the_language_then_falls_back()
    {
        var steps = JsonDocument.Parse("{\"en\":\"English\",\"ar\":\"عربي\",\"pt-BR\":\"Brasil\"}").RootElement;
        Assert.Equal("English", VerifySettings.StepsFor(steps, "en"));
        Assert.Equal("English", VerifySettings.StepsFor(steps, "en-GB"));
        Assert.Equal("عربي", VerifySettings.StepsFor(steps, "ar"));
        Assert.Equal("Brasil", VerifySettings.StepsFor(steps, "pt-BR"));
        Assert.Null(VerifySettings.StepsFor(steps, "de"));
        Assert.Null(VerifySettings.StepsFor(JsonDocument.Parse("{}").RootElement, "en"));
    }

    [Fact]
    public void The_quota_line_is_planned_attempts_times_charged_calls_and_follows_the_rename_switch()
    {
        var consumer = new VerificationQuotaConsumer();
        Assert.Equal("verify.rename", consumer.FeatureKey);
        Assert.Equal("verify.rename.enabled", consumer.EnabledSettingKey);
        Assert.Equal([ApiCallSource.Verify], consumer.SourceTags);
        var ctx = new QuotaContext(new SiteSettings(), new SettingsView(new Dictionary<string, object>()), QuotaFacts.Empty, QuotaScenario.NormalDay);
        var line = Assert.Single(consumer.Estimate(ctx));
        Assert.Equal(80, line.CallsPerDay); // 40 codes a day x 2 charged calls, the spec's figure
        Assert.Equal(CostClass.Charged, line.Cost);
        Assert.Equal("player", line.CostKind);
        Assert.False(ApiCallSource.Background.Contains(ApiCallSource.Verify), "a person pressing Check is not background work");
    }

    [Fact]
    public void Review_attempts_get_warn_after_the_set_hours_and_bad_after_twice_that()
    {
        var now = Created;
        Assert.Equal(QueueSeverity.Info, QueueRules.Review(now.AddHours(-23), now, 24));
        Assert.Equal(QueueSeverity.Warn, QueueRules.Review(now.AddHours(-25), now, 24));
        Assert.Equal(QueueSeverity.Bad, QueueRules.Review(now.AddHours(-49), now, 24));
        Assert.Equal(QueueSeverity.Info, QueueRules.Review(null, now, 24));
    }
}
