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
    string? ActiveItem,
    ThemeId Theme,
    string Mood,
    int? AllianceHue,
    string Section,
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
    DateTime NowUtc,
    ShellOptions Options,
    IReadOnlyList<MeLink> MeLinks,
    int CodesBadge,
    Changelog.NavDotSet Dots
)
{
    /// <summary>Unread inbox items for the account menu; null when the Notifications page is not offered to this visitor.</summary>
    public int? UnreadAlerts { get; init; }

    /// <summary>The header strip under the header (reset countdown and today's events); null when it is off, hidden here or has nothing to show.</summary>
    public DayStripVm? DayStrip { get; init; }

    /// <summary>False when the owner switched the live edge line (<c>kvk.warroom.chrome_glow</c>) off: the mood still tints the aurora.</summary>
    public bool LiveEdge { get; init; } = true;

    /// <summary>The footer "Feedback" link with the page the visitor is on; null when the <c>feedback.send</c> gate does not allow this visitor.</summary>
    public string? FeedbackLink { get; init; }

    public bool SignedIn => UserId is not null;

    public string? HomeKid => Home?.Kid.ToString(CultureInfo.InvariantCulture);

    /// <summary>The tab being shown as active, with its pages (null when the page is in no tab).</summary>
    public NavTab? Active => ActiveTab is null ? null : Tabs.FirstOrDefault(t => t.Id == ActiveTab);

    /// <summary><c>"page"</c> for the item of the page being shown (for <c>aria-current</c>), else null.</summary>
    public string? Current(string itemKey) => itemKey == ActiveItem ? "page" : null;

    /// <summary>The language the page is in, as the header button shows it.</summary>
    public CultureInfo CurrentCulture => Cultures.FirstOrDefault(c => c.Name == Culture) ?? CultureInfo.GetCultureInfo(Culture);
}

/// <summary>The owner's switches for the shell (Admin &gt; Settings &gt; Navigation).</summary>
public sealed record ShellOptions(bool LanguageButton, bool SubnavStrip, bool TabbarSearchButton, bool CodesBadge);
