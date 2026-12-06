using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>What the owner may do while viewing as a user. Read-only is the default and the only mode unless full access is switched on.</summary>
public enum ViewAsMode
{
    ReadOnly,
    Full,
}

public static class ViewAsModes
{
    public static string Key(ViewAsMode mode) => mode == ViewAsMode.Full ? "full" : "readonly";

    public static bool TryParse(string? key, out ViewAsMode mode)
    {
        mode = ViewAsMode.ReadOnly;
        switch (key)
        {
            case "readonly":
                return true;
            case "full":
                mode = ViewAsMode.Full;
                return true;
            default:
                return false;
        }
    }
}

/// <summary>One owner view of one account, as stored in <c>view_as_sessions</c>. <see cref="OwnerUserId"/> is null for the break-glass owner.</summary>
public sealed record ViewAsSession(
    string Id,
    long? OwnerUserId,
    long TargetUserId,
    ViewAsMode Mode,
    DateTime StartedUtc,
    DateTime ExpiresUtc,
    DateTime? EndedUtc,
    string? EndReason
);

/// <summary>Why a session ended; stored as <c>end_reason</c> and shown in the audit log.</summary>
public static class ViewAsEnd
{
    public const string Stopped = "stopped";
    public const string Expired = "expired";
    public const string OwnerSignedOut = "owner-signed-out";
    public const string TargetIneligible = "target-ineligible";
    public const string Disabled = "disabled";
    public const string FullAccessOff = "full-access-off";
}

/// <summary>
/// The valid view-as session of the current request, kept in <c>HttpContext.Items</c> by <see cref="ViewAsMiddleware"/>. The
/// <see cref="Principal"/> is what <c>HttpContext.User</c> and <see cref="CurrentVisitor"/> are while the request runs.
/// </summary>
public sealed class ViewAsState(ViewAsSession session, UserAccount target, ClaimsPrincipal principal)
{
    public const string ItemKey = "viewas";

    /// <summary>Set (to a reason code) on a request the policy refused; the status page re-run reads it.</summary>
    public const string BlockItemKey = "viewas.block";

    /// <summary>Set (to an end reason) on the request that found the session over; the layout shows a one-time notice.</summary>
    public const string EndedItemKey = "viewas.ended";

    public ViewAsSession Session { get; } = session;
    public UserAccount Target { get; } = target;
    public ClaimsPrincipal Principal { get; } = principal;

    public static ViewAsState? Of(HttpContext? context) => context?.Items[ItemKey] as ViewAsState;
}
