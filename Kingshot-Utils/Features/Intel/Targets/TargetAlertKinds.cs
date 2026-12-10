using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// The bits of <c>user_targets.alert_mask</c> and the kind of a <see cref="TargetAlert"/> (spec S4 §6.3). Mask 0 means all kinds. S4-k writes the
/// alerts; S4-h only names the bits so the reader of the alerts (S9 Home) and the matcher agree.
/// </summary>
public static class TargetAlertKinds
{
    public const int PowerMove = 1;
    public const int AllianceMove = 2;
    public const int Transfer = 4;
    public const int Rename = 8;
    public const int TownCenter = 16;
    public const int Roster = 32;
    public const int PowerSwing = 64;

    /// <summary>The alert-kind bit of a change-event kind; 0 for a kind that never alerts (a promotion, a kills jump, a moved city).</summary>
    public static int OfEvent(string eventKind) =>
        eventKind switch
        {
            ChangeKinds.PowerUp or ChangeKinds.PowerDown => PowerMove,
            ChangeKinds.AllianceJoin or ChangeKinds.AllianceLeave or ChangeKinds.AllianceMove => AllianceMove,
            ChangeKinds.Transfer => Transfer,
            ChangeKinds.Rename or ChangeKinds.AllianceRenamed => Rename,
            ChangeKinds.TcUp => TownCenter,
            ChangeKinds.MemberJoined or ChangeKinds.MemberLeft => Roster,
            ChangeKinds.PowerSwing => PowerSwing,
            _ => 0,
        };
}
