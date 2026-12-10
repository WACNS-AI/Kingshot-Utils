using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Profile;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>The words of an alliance change event (spec S4 §4.3). Names and numbers come wrapped in direction isolates, so Arabic names beside Latin tags keep their order.</summary>
public static class AllianceChangeText
{
    public static string Sentence(IStringLocalizer l, ChangeEventVm e, string? memberName)
    {
        string Name(string? value) => string.IsNullOrWhiteSpace(value) ? "" : ProfileText.Iso(value.Trim());
        var who = string.IsNullOrWhiteSpace(memberName) ? l["Alliances.Changes.SomeMember"].Value : Name(memberName);
        var pct = e.Pct is { } p ? ProfileText.Ltr(Math.Abs(Math.Round(p, 1)).ToString("0.#", NumberHtmlExtensions.DisplayFormat()) + "%") : "";
        var delta = e.Delta is { } d ? ProfileText.Ltr(ProfileText.Compact(l, d, signed: true)) : "";
        return e.Kind switch
        {
            ChangeKinds.MemberJoined => l["Alliances.Changes.MemberJoined", who].Value,
            ChangeKinds.MemberLeft => l["Alliances.Changes.MemberLeft", who].Value,
            ChangeKinds.MemberPromoted => l["Alliances.Changes.MemberPromoted", who, ProfileText.Ltr("R" + e.From), ProfileText.Ltr("R" + e.To)].Value,
            ChangeKinds.MemberDemoted => l["Alliances.Changes.MemberDemoted", who, ProfileText.Ltr("R" + e.From), ProfileText.Ltr("R" + e.To)].Value,
            ChangeKinds.AllianceRenamed when e.Delta == ChangeKinds.NameOnly => l["Alliances.Changes.NameChanged", Name(e.From), Name(e.To)].Value,
            ChangeKinds.AllianceRenamed => l["Alliances.Changes.TagChanged", Name(e.From), Name(e.To)].Value,
            ChangeKinds.PowerSwing when e.Delta < 0 => l["Alliances.Changes.PowerDown", pct, delta].Value,
            ChangeKinds.PowerSwing => l["Alliances.Changes.PowerUp", pct, delta].Value,
            _ => "",
        };
    }

    public static string Icon(ChangeEventVm e) =>
        e.Kind switch
        {
            ChangeKinds.PowerSwing => e.Delta < 0 ? "down" : "up",
            ChangeKinds.AllianceRenamed => "name",
            ChangeKinds.MemberPromoted => "up",
            ChangeKinds.MemberDemoted => "down",
            _ => "alliance",
        };

    public static string Tone(ChangeEventVm e) =>
        e.Kind switch
        {
            ChangeKinds.MemberPromoted => "good",
            ChangeKinds.PowerSwing => e.Delta < 0 ? "warn" : "good",
            ChangeKinds.MemberDemoted => "warn",
            _ => "neutral",
        };
}
