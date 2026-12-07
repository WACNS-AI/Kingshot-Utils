using System.Globalization;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// Everything the page shell (<c>_Layout</c>) needs about the request, worked out once by <see cref="ShellModelFactory"/>:
/// the language, the menu (gated pages dropped), the theme and mood, the signed-in visitor and the home kingdom.
/// </summary>
public sealed record ShellModel(
    string Culture,
    bool Rtl,
    string SiteName,
    string Canonical,
    IReadOnlyList<NavTab> Tabs,
    string? ActiveTab,
    ThemeId Theme,
    string Mood,
    int? AllianceHue,
    string Section,
    bool SectionInMenu,
    string ReturnUrl,
    string PageUrl,
    string? Banner,
    IReadOnlyList<CultureInfo> Cultures,
    HomeChoice? Home,
    bool ShowSignIn,
    long? UserId,
    bool IsOwner,
    string? DisplayName,
    string? AvatarUrl,
    DateTime NowUtc
)
{
    /// <summary>Unread inbox items for the account menu; null when the Notifications page is not offered to this visitor.</summary>
    public int? UnreadAlerts { get; init; }

    public bool SignedIn => UserId is not null;

    public string? HomeKid => Home?.Kid.ToString(CultureInfo.InvariantCulture);

    public NavTab? More => Tabs.FirstOrDefault(t => t.Id == "more");

    /// <summary><c>"page"</c> for the link of the page being shown (for <c>aria-current</c>), else null.</summary>
    public string? Current(string section) => SectionInMenu && section == Section ? "page" : null;

    /// <summary>The links of a tab; the account page is for signed-in visitors (others use the sign-in link in the header).</summary>
    public IEnumerable<NavLink> Visible(NavTab tab) => tab.Links.Where(l => l.Section != "account" || SignedIn);
}
