using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Verification;

/// <summary>
/// Faster verification's settings (group <c>verify</c>, shown on Admin, Verification). Every limit of the rename check is here, and the
/// rename path has its own switch (<see cref="RenameEnabled"/>) because the game's rename cost is not known: the owner can turn it off.
/// </summary>
public static class VerifySettings
{
    public const string Group = "verify";

    public static readonly SettingKey<bool> Enabled = new("verify.enabled");
    public static readonly SettingKey<bool> RenameEnabled = new("verify.rename.enabled");
    public static readonly SettingKey<int> CodeLength = new("verify.rename.code_length");
    public static readonly SettingKey<int> TtlMinutes = new("verify.rename.ttl_minutes");
    public static readonly SettingKey<int> MaxChecks = new("verify.rename.max_checks");
    public static readonly SettingKey<int> PollSeconds = new("verify.rename.poll_seconds");
    public static readonly SettingKey<int> ChecksPerHour = new("verify.rename.checks_per_hour");
    public static readonly SettingKey<int> AttemptsPerDay = new("verify.attempts_per_day");
    public static readonly SettingKey<string> ClaimOverVerified = new("verify.rename.claim_over_verified");
    public static readonly SettingKey<bool> AutoApproveClaims = new("verify.rename.auto_approve_claims");
    public static readonly SettingKey<int> PlanAttemptsPerDay = new("verify.rename.plan_attempts_per_day");
    public static readonly SettingKey<decimal> ChargedPerAttempt = new("verify.rename.charged_per_attempt");
    public static readonly SettingKey<int> AttemptKeepDays = new("verify.attempt.keep_days");
    public static readonly SettingKey<int> SweepIntervalMinutes = new("verify.sweep.interval_minutes");
    public static readonly SettingKey<JsonElement> RenameSteps = new("verify.help.rename_steps");

    /// <summary>What a passed rename does to a claim on an ID a strongly verified account holds.</summary>
    public const string ClaimQueue = "queue", ClaimAuto = "auto", ClaimRefuse = "refuse";

    public static readonly IReadOnlyList<string> ClaimModes = [ClaimQueue, ClaimAuto, ClaimRefuse];

    private static SettingDef Def(string key, SettingType type, object def, string name, double? min = null, double? max = null, string? unit = null) =>
        new(key, type, def, Group, $"Settings.Verify.{name}", $"Settings.Verify.{name}Help", min, max, Unit: unit);

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions()
    {
        yield return Def(Enabled.Key, SettingType.Bool, true, "Enabled");
        yield return Def(RenameEnabled.Key, SettingType.Bool, true, "RenameEnabled");
        yield return Def(CodeLength.Key, SettingType.Int, 4, "CodeLength", 3, 8);
        yield return Def(TtlMinutes.Key, SettingType.Int, 30, "TtlMinutes", 5, 1440, "min");
        yield return Def(MaxChecks.Key, SettingType.Int, 6, "MaxChecks", 1, 20);
        yield return Def(PollSeconds.Key, SettingType.Int, 20, "PollSeconds", 10, 120, "s");
        yield return Def(ChecksPerHour.Key, SettingType.Int, 12, "ChecksPerHour", 1, 120);
        yield return Def(AttemptsPerDay.Key, SettingType.Int, 5, "AttemptsPerDay", 1, 50);
        yield return Def(ClaimOverVerified.Key, SettingType.Enum, ClaimQueue, "ClaimOverVerified") with { Allowed = ClaimModes };
        yield return Def(AutoApproveClaims.Key, SettingType.Bool, true, "AutoApproveClaims");
        yield return Def(PlanAttemptsPerDay.Key, SettingType.Int, 40, "PlanAttemptsPerDay", 0, 10000);
        yield return Def(ChargedPerAttempt.Key, SettingType.Decimal, 2m, "ChargedPerAttempt", 0, 20);
        yield return Def(AttemptKeepDays.Key, SettingType.Int, 30, "AttemptKeepDays", 1, 365, "days");
        yield return Def(SweepIntervalMinutes.Key, SettingType.Int, 5, "SweepIntervalMinutes", 1, 60, "min");
        yield return Def(RenameSteps.Key, SettingType.Json, JsonDocument.Parse("{}").RootElement.Clone(), "RenameSteps") with { Validate = ValidateSteps };
    }

    /// <summary>The steps text is an object of language code to text: <c>{"en": "...", "ar": "..."}</c>. A language with no entry uses the built-in text.</summary>
    private static string? ValidateSteps(object value)
    {
        if (value is not JsonElement e || e.ValueKind != JsonValueKind.Object)
            return "Settings.Verify.StepsInvalid";
        foreach (var p in e.EnumerateObject())
            if (p.Value.ValueKind != JsonValueKind.String || p.Name.Length is < 2 or > 10 || p.Value.GetString()!.Length > 1000)
                return "Settings.Verify.StepsInvalid";
        return null;
    }

    /// <summary>The owner's steps text for a language (two-letter code first, then the whole culture name), or null for the built-in text.</summary>
    public static string? StepsFor(JsonElement steps, string culture)
    {
        if (steps.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var key in new[] { culture, culture.Split('-')[0] })
            if (steps.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } text)
                return text;
        return null;
    }
}
