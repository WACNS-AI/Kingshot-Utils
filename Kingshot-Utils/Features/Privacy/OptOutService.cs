using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>
/// Opting out, for the player themselves. A signed-in verified holder (by a strong method) is removed at once; anyone else
/// files a request that waits for the owner, as before. Always hands back a receipt.
/// </summary>
public interface IOptOutService
{
    /// <summary>
    /// Files a request (source <c>form</c>), or, when the requester is signed in, verified for this governor ID by a method in
    /// <c>privacy.auto_accept_methods</c> and <c>privacy.auto_accept_verified</c> is on, accepts it at once (source <c>self</c>).
    /// </summary>
    Task<RemovalReceipt> RequestAsync(
        long? userId,
        string governorId,
        string? reason,
        string? contact,
        string? ip,
        CancellationToken ct = default
    );

    /// <summary>Opts back in: only for a <c>self</c> removal of the caller's own verified governor. False when not allowed (the owner undoes the rest in admin).</summary>
    Task<bool> UndoAsync(long userId, string governorId, CancellationToken ct = default);

    /// <summary>True when <see cref="UndoAsync"/> would be allowed: the caller's own verified governor, removed by a <c>self</c> request.</summary>
    Task<bool> CanUndoAsync(long userId, string governorId, CancellationToken ct = default);
}

public sealed class OptOutService(PlayerRemovals removals, IGovernorVerification verification, ISiteSettingsService settings)
    : IOptOutService
{
    public async Task<RemovalReceipt> RequestAsync(
        long? userId,
        string governorId,
        string? reason,
        string? contact,
        string? ip,
        CancellationToken ct = default
    )
    {
        governorId = PlayerRemovals.CanonicalId(governorId.Trim());
        var instant = userId is { } uid && await MayOptOutAtOnceAsync(uid, governorId, ct);
        var receipt = await removals.RequestAsync(
            governorId,
            contact,
            reason ?? "",
            ip,
            userId,
            instant ? RemovalSources.Self : RemovalSources.Form,
            ct
        );
        if (!instant)
            return receipt;

        var accepted = false;
        try
        {
            accepted = await removals.AcceptAsync(receipt.RequestId, userId, RemovalSources.Self, ct);
        }
        finally
        {
            // The accept failed or lost a race. Tell the owner only when this request is still open: a lost race closed it with the other accept.
            if (!accepted && await StillPendingAsync(receipt.RequestId))
                await removals.PublishRequestedAsync(receipt.RequestId, governorId, CancellationToken.None);
        }

        return receipt;
    }

    /// <summary>
    /// True while the request is still open. When the status cannot be read (the database that failed the accept is
    /// still down) the owner is told anyway, and the accept's own exception is not replaced by this one.
    /// </summary>
    private async Task<bool> StillPendingAsync(long requestId)
    {
        try
        {
            return await removals.StatusAsync(requestId, CancellationToken.None) == "pending";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return true;
        }
    }

    public async Task<bool> UndoAsync(long userId, string governorId, CancellationToken ct = default)
    {
        if (!await CanUndoAsync(userId, governorId, ct))
            return false;
        return await removals.UndoAsync(PlayerRemovals.CanonicalId(governorId.Trim()), ct);
    }

    public async Task<bool> CanUndoAsync(long userId, string governorId, CancellationToken ct = default)
    {
        governorId = PlayerRemovals.CanonicalId(governorId.Trim());
        var info = await verification.GetAsync(userId, ct);
        if (info is null || PlayerRemovals.CanonicalId(info.GovernorId) != governorId)
            return false;
        return await removals.SourceAsync(governorId, ct) == RemovalSources.Self;
    }

    private async Task<bool> MayOptOutAtOnceAsync(long userId, string governorId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        if (!s.PrivacyAutoAcceptVerified)
            return false;
        var info = await verification.GetAsync(userId, ct);
        if (info is null || PlayerRemovals.CanonicalId(info.GovernorId) != governorId)
            return false;
        return s.PrivacyAutoAcceptMethods.Contains(info.Method, StringComparer.Ordinal);
    }
}
