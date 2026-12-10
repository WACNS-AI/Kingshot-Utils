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

    /// <summary>Every kind bit, in the order the edit sheet lists them.</summary>
    public static readonly IReadOnlyList<int> All = [PowerMove, AllianceMove, Transfer, Rename, TownCenter, Roster, PowerSwing];

    /// <summary>The kinds a target of this kind can ever receive (what the edit sheet offers).</summary>
    public static IReadOnlyList<int> For(TargetKind kind) =>
        kind switch
        {
            TargetKind.Player => [PowerMove, AllianceMove, Transfer, Rename, TownCenter],
            TargetKind.Alliance => [Rename, Roster, PowerSwing],
            _ => [Transfer, PowerSwing],
        };

    /// <summary>True when the target's mask lets the kind through (mask 0 means all kinds).</summary>
    public static bool Allows(int mask, int kind) => mask == 0 || (mask & kind) != 0;

    /// <summary>The mask to store from the kinds a member ticked: only kinds the target can receive count, and all of them (or none) is stored as 0 = all.</summary>
    public static int MaskOf(TargetKind kind, IEnumerable<int> ticked)
    {
        var offered = For(kind);
        var picked = ticked.Where(offered.Contains).Distinct().ToList();
        return picked.Count == 0 || picked.Count == offered.Count ? 0 : picked.Aggregate(0, (m, b) => m | b);
    }

    /// <summary>The resource key of a kind's name ("Power move", "Roster"...).</summary>
    public static string NameKey(int kind) =>
        kind switch
        {
            PowerMove => "Targets.AlertKind.PowerMove",
            AllianceMove => "Targets.AlertKind.AllianceMove",
            Transfer => "Targets.AlertKind.Transfer",
            Rename => "Targets.AlertKind.Rename",
            TownCenter => "Targets.AlertKind.TownCenter",
            Roster => "Targets.AlertKind.Roster",
            _ => "Targets.AlertKind.PowerSwing",
        };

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
