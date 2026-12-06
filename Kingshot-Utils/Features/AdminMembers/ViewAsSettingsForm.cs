using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>The "View as user" settings as typed on Admin → Users. Unchecked switches post nothing, so they bind to false.</summary>
public sealed class ViewAsSettingsForm
{
    public bool ViewAsEnabled { get; set; }
    public bool ViewAsFullAccessEnabled { get; set; }
    public int? ViewAsMinutes { get; set; }
    public bool ViewAsNotifyUser { get; set; }
    public int? ViewAsMaxStartsPerHour { get; set; }

    public bool IsValid =>
        ViewAsMinutes is >= SiteSettings.MinViewAsMinutes and <= SiteSettings.MaxViewAsMinutes
        && ViewAsMaxStartsPerHour is >= SiteSettings.MinViewAsMaxStartsPerHour and <= SiteSettings.MaxViewAsMaxStartsPerHour;
}
