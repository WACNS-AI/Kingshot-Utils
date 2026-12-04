using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>Every claim setting as typed on Admin → Claims.</summary>
public sealed class ClaimSettingsForm
{
    public bool ClaimsEnabled { get; set; }
    public string? ClaimContactGovernorId { get; set; }
    public int? ClaimScreenshotMaxKb { get; set; }
    public int? ClaimMaxOpenPerAccount { get; set; }
    public int? ClaimScreenshotKeepDays { get; set; }
    public int? ClaimNoticeDays { get; set; }

    public static ClaimSettingsForm From(SiteSettings s) =>
        new()
        {
            ClaimsEnabled = s.ClaimsEnabled,
            ClaimContactGovernorId = s.ClaimContactGovernorId,
            ClaimScreenshotMaxKb = s.ClaimScreenshotMaxKb,
            ClaimMaxOpenPerAccount = s.ClaimMaxOpenPerAccount,
            ClaimScreenshotKeepDays = s.ClaimScreenshotKeepDays,
            ClaimNoticeDays = s.ClaimNoticeDays,
        };

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(ClaimScreenshotMaxKb)] = (64, 10240),
        [nameof(ClaimMaxOpenPerAccount)] = (1, 10),
        [nameof(ClaimScreenshotKeepDays)] = (0, 365),
        [nameof(ClaimNoticeDays)] = (1, 365),
    };

    public int? Value(string name) => (int?)typeof(ClaimSettingsForm).GetProperty(name)!.GetValue(this);
}
