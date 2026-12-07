namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>The manager-role switches as typed on Admin → Users. Unchecked switches post nothing, so they bind to false.</summary>
public sealed class ManagerSettingsForm
{
    public bool ManagerRoleEnabled { get; set; }
    public bool ManagerCanChange { get; set; }
}
