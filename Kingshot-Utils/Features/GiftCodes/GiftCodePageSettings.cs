using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>Catalog settings of the gift-codes page (group <c>giftcodes</c>, edited on /admin/gift-codes).</summary>
public static class GiftCodePageSettings
{
    public static readonly SettingKey<int> ExpirySoonHours = new("giftcodes.expiry_soon_hours");
    public static readonly SettingKey<int> ExpiryUrgentMinutes = new("giftcodes.expiry_urgent_minutes");
    public static readonly SettingKey<int> CheckedShowHours = new("giftcodes.checked_show_hours");
    public static readonly SettingKey<bool> ShowClaimCounts = new("giftcodes.show_claim_counts");
    public static readonly SettingKey<int> ClaimCountMin = new("giftcodes.claim_count_min");
    public static readonly SettingKey<int> ActivePageSize = new("giftcodes.page.active_page_size");
    public static readonly SettingKey<int> CopyAllMax = new("giftcodes.copy_all_max");
    public static readonly SettingKey<string> CopyAllSeparator = new("giftcodes.copy_all_separator");

    /// <summary>The allowed values of <c>giftcodes.copy_all_separator</c>.</summary>
    public static readonly IReadOnlyList<string> Separators = ["newline", "comma", "space"];

    /// <summary>What "Copy all" puts between two codes.</summary>
    public static string SeparatorText(string? name) =>
        name switch
        {
            "comma" => ", ",
            "space" => " ",
            _ => "\n",
        };

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions =>
        [
            new SettingDef(ExpirySoonHours.Key, SettingType.Int, 6, "giftcodes", "Settings.GiftCodes.ExpirySoonHours", "Settings.GiftCodes.ExpirySoonHoursHelp", Min: 1, Max: 168, Unit: "h"),
            new SettingDef(ExpiryUrgentMinutes.Key, SettingType.Int, 60, "giftcodes", "Settings.GiftCodes.ExpiryUrgentMinutes", "Settings.GiftCodes.ExpiryUrgentMinutesHelp", Min: 1, Max: 1440, Unit: "min"),
            new SettingDef(CheckedShowHours.Key, SettingType.Int, 12, "giftcodes", "Settings.GiftCodes.CheckedShowHours", "Settings.GiftCodes.CheckedShowHoursHelp", Min: 0, Max: 168, Unit: "h"),
            new SettingDef(ShowClaimCounts.Key, SettingType.Bool, true, "giftcodes", "Settings.GiftCodes.ShowClaimCounts", "Settings.GiftCodes.ShowClaimCountsHelp"),
            new SettingDef(ClaimCountMin.Key, SettingType.Int, 3, "giftcodes", "Settings.GiftCodes.ClaimCountMin", "Settings.GiftCodes.ClaimCountMinHelp", Min: 1, Max: 10000),
            new SettingDef(ActivePageSize.Key, SettingType.Int, 50, "giftcodes", "Settings.GiftCodes.ActivePageSize", "Settings.GiftCodes.ActivePageSizeHelp", Min: 5, Max: 100),
            new SettingDef(CopyAllMax.Key, SettingType.Int, 50, "giftcodes", "Settings.GiftCodes.CopyAllMax", "Settings.GiftCodes.CopyAllMaxHelp", Min: 1, Max: 100),
            new SettingDef(CopyAllSeparator.Key, SettingType.Enum, "newline", "giftcodes", "Settings.GiftCodes.CopyAllSeparator", "Settings.GiftCodes.CopyAllSeparatorHelp", Allowed: Separators),
        ];
}
