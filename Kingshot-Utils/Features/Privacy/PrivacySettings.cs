using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>
/// The privacy pages' settings (group <c>privacy</c>, shown on Admin, Removals): the days the status page promises, how long a requester's contact and
/// address are kept after a decision, how long the request row itself is kept, the status page's per-address limit, and how often the sweep runs.
/// The opt-out rules (<c>privacy.auto_accept_*</c>, <c>privacy.surface.*</c>) live in the site settings and are edited on the same page.
/// </summary>
public static class PrivacySettings
{
    public const string Group = "privacy";

    /// <summary>Days promised for a review; also the point where a waiting request turns red in the Needs you queue (it was defined with the queue until this piece merged).</summary>
    public static readonly SettingKey<int> RemovalReviewTargetDays = new("privacy.removal.review_target_days");

    /// <summary>Contact and address are cleared this many days after a decision (0: at once).</summary>
    public static readonly SettingKey<int> RemovalContactKeepDays = new("privacy.removal.contact_keep_days");

    /// <summary>The request row is deleted this many days after a decision.</summary>
    public static readonly SettingKey<int> RemovalReceiptKeepDays = new("privacy.removal.receipt_keep_days");

    /// <summary>The status page's limit per address and minute (its own limiter policy).</summary>
    public static readonly SettingKey<int> StatusPerIpPerMinute = new("privacy.status.per_ip_per_minute");

    /// <summary>Minutes between runs of the receipt sweep.</summary>
    public static readonly SettingKey<int> SweepIntervalMinutes = new("privacy.sweep.interval_minutes");

    /// <summary>Longest note the owner may leave for the requester.</summary>
    public static readonly SettingKey<int> DecisionNoteMaxLength = new("privacy.removal.note_max_length");

    /// <summary>Whether <c>/account/privacy</c> shows the Clear buttons (off: the page only lists and links).</summary>
    public static readonly SettingKey<bool> MyDataClearEnabled = new("privacy.my_data.clear_enabled");

    /// <summary>The contact line on the public privacy page: an object of language code to text (<c>{"en":"...","ar":"..."}</c>); empty shows no line.</summary>
    public static readonly SettingKey<JsonElement> ContactText = new("privacy.contact_text");

    private static string? ValidateContactText(object value)
    {
        if (value is not JsonElement e || e.ValueKind != JsonValueKind.Object)
            return "Settings.Privacy.ContactTextInvalid";
        foreach (var p in e.EnumerateObject())
            if (p.Value.ValueKind != JsonValueKind.String || p.Name.Length is < 2 or > 10 || p.Value.GetString()!.Length > 500)
                return "Settings.Privacy.ContactTextInvalid";
        return null;
    }

    private static SettingDef Int(string key, int value, int min, int max, string name, string? unit = null) =>
        new(key, SettingType.Int, value, Group, $"Settings.Privacy.{name}", $"Settings.Privacy.{name}Help", min, max, Unit: unit);

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        Int("privacy.removal.review_target_days", 7, 1, 90, "RemovalReviewTargetDays", "d"),
        Int("privacy.removal.contact_keep_days", 90, 0, 365, "RemovalContactKeepDays", "d"),
        Int("privacy.removal.receipt_keep_days", 365, 30, 3650, "RemovalReceiptKeepDays", "d"),
        Int("privacy.removal.note_max_length", 300, 20, 300, "RemovalNoteMaxLength", "chars"),
        Int("privacy.status.per_ip_per_minute", 20, 1, 600, "StatusPerIpPerMinute"),
        Int("privacy.sweep.interval_minutes", 60, 5, 1440, "SweepIntervalMinutes", "min"),
        new("privacy.my_data.clear_enabled", SettingType.Bool, true, Group, "Settings.Privacy.MyDataClearEnabled", "Settings.Privacy.MyDataClearEnabledHelp"),
        new(
            "privacy.contact_text",
            SettingType.Json,
            JsonDocument.Parse("{}").RootElement.Clone(),
            Group,
            "Settings.Privacy.ContactText",
            "Settings.Privacy.ContactTextHelp",
            Validate: ValidateContactText
        ),
    ];
}
