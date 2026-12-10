namespace Kingshot_Utils.Features.Notifications;

/// <summary>The feature keys of the Notifications page (spec 4.2, section 9).</summary>
public static class NotifyFeatures
{
    /// <summary>The inbox and the alert settings (<c>/notifications</c>); signed-in by default.</summary>
    public const string Manage = "notifications.manage";

    /// <summary>Turning web push on for a device (S6-4); signed-in by default. Push needs an account (spec D7).</summary>
    public const string Push = "notifications.push";
}
