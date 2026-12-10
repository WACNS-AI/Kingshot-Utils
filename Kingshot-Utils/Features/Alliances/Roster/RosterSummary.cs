using System.Globalization;
using System.Text;
using Kingshot_Utils.Features.Intel.Profile;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>
/// The text of "Copy roster summary" (spec S4 §6.9): a header line, the member count and total power, the strongest members, the quiet count
/// when the visitor may see it, and a link that opens the roster in the order and filters on screen. Opted-out members are dropped by the caller
/// before the rows arrive. Never shield, burn or location.
/// </summary>
public static class RosterSummary
{
    public static string Build(
        IStringLocalizer l,
        AllianceDetailsVm a,
        IReadOnlyList<AllianceMemberVm> visibleRoster,
        int totalMembers,
        int topMembers,
        int? quietCount,
        string link
    )
    {
        var sb = new StringBuilder();
        var name = string.IsNullOrWhiteSpace(a.Name) ? "" : " " + a.Name.Trim();
        sb.Append(l["Alliances.Summary.Header", "[" + a.Tag + "]" + name, a.Kid.ToString(CultureInfo.InvariantCulture)].Value).Append('\n');
        var power = a.Power ?? (visibleRoster.Any(m => m.Power is not null) ? visibleRoster.Where(m => m.Power is not null).Sum(m => m.Power!.Value) : null);
        sb.Append(
                power is { } p
                    ? l["Alliances.Summary.Totals", totalMembers.ToString(CultureInfo.InvariantCulture), ProfileText.Compact(l, p)].Value
                    : l["Alliances.Summary.Members", totalMembers.ToString(CultureInfo.InvariantCulture)].Value
            )
            .Append('\n');
        var top = visibleRoster
            .Where(m => m.Power is not null && !string.IsNullOrWhiteSpace(m.NickName))
            .OrderByDescending(m => m.Power)
            .ThenBy(m => m.GovernorId.Length)
            .ThenBy(m => m.GovernorId, StringComparer.Ordinal)
            .Take(topMembers)
            .ToList();
        if (top.Count > 0)
        {
            sb.Append(l["Alliances.Summary.Top", top.Count.ToString(CultureInfo.InvariantCulture)].Value).Append('\n');
            for (var i = 0; i < top.Count; i++)
                sb.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". ").Append(top[i].NickName!.Trim()).Append(" - ").Append(ProfileText.Compact(l, top[i].Power!.Value)).Append('\n');
        }

        if (quietCount is { } q)
            sb.Append(l["Alliances.Summary.Quiet", q.ToString(CultureInfo.InvariantCulture)].Value).Append('\n');
        sb.Append(link);
        return sb.ToString();
    }
}
