namespace Kingshot_Utils.Features.Privacy;

/// <summary>The "your player" block of <c>/account/privacy</c>: what the opt-out state is and what the signed-in user may do about it.</summary>
public sealed record MyPlayerVm(string? GovernorId, bool OptedOut, bool CanOptBackIn, bool Verified);

/// <summary>What <c>/account/privacy</c> shows: one row per store with a count, a result line after a clear, and the player block.</summary>
/// <param name="ClearEnabled"><c>privacy.my_data.clear_enabled</c>: off hides every Clear button, the browser ones included.</param>
public sealed record MyDataVm(
    IReadOnlyList<MyStoreRow> Rows,
    MyPlayerVm Player,
    string? ClearedName,
    int ClearedCount,
    bool Error,
    bool PlayerBackIn,
    bool ClearEnabled = true
);

/// <summary>Where a store that one click cannot clear sends the user: the page that manages it, or "delete my account".</summary>
public static class MyDataLinks
{
    public const string DeleteAccount = "/privacy/delete-data";

    /// <summary>
    /// The browser stores <c>/account/privacy</c> shows and clears on the client (js/features/my-data.js maps the first value to the storage key):
    /// every browser descriptor the user may clear.
    /// </summary>
    public static IReadOnlyList<(string Attr, string Store)> BrowserRows { get; } =
    [("device-hint", "key_device_hint"), ("recents", "key_recents")];

    public static string For(string key) =>
        key switch
        {
            "governor_links"
            or "governor_verifications"
            or "governor_claims"
            or "verification_attempts"
            or "verification_checks"
            or "verification_images" => "/account/verify",
            "notification_delivery" or "notification_message" or "notification_pref" or "notification_user_settings" => "/notifications",
            "watchlist" or "claim_runs" or "gift_receipt_seen" => "/account",
            "event_signups" => "/sign-ups/mine",
            "player_removal_requests" => "/privacy/remove-player",
            _ => DeleteAccount,
        };
}
