using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Me;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.ViewComponents;

/// <summary>What the Track button shows: sign in, track (with a group choice), tracking (edit, stop), or the limit reached.</summary>
public sealed record TrackButtonVm(string State, string Kind, string Key, string ReturnUrl, long? TargetId, IReadOnlyList<TargetGroup> Groups, int Count, int Cap)
{
    public const string SignIn = "signin", Available = "available", Tracked = "tracked", AtCap = "cap";
}

/// <summary>
/// "Track" on a player, alliance or kingdom page (spec S4 §4.7). Signed out it leads to sign-in and back; signed in it adds the target to My targets
/// (with an optional group) and, once tracked, offers Edit and Stop tracking. Draws nothing when the <c>intel.targets</c> feature is not open to this visitor.
/// </summary>
public sealed class TrackButtonViewComponent(IAccessService access, IMeAccessor me, TargetStore store, MyTargets mine, Kingshot_Utils.Features.Accounts.AuthProviderStore providers) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(string kind, string key)
    {
        var ct = HttpContext.RequestAborted;
        var returnUrl = HttpContext.Request.Path + HttpContext.Request.QueryString;
        if (TargetKeys.ParseKind(kind) is not { } k || TargetKeys.Normalise(k, key) is not { } target)
            return Content("");
        var gate = await access.GateAsync(MyTargets.FeatureKey, ct);
        if (gate is FeatureGate.NeedsSignIn)
        {
            // With no sign-in provider switched on the button would lead nowhere: draw nothing, like the gate notice drops its link.
            if (!providers.GetAll().Any(p => p.Enabled))
                return Content("");
            return View(new TrackButtonVm(TrackButtonVm.SignIn, kind, target.Key, returnUrl, null, [], 0, 0));
        }
        if (gate is not FeatureGate.Allowed || await me.GetAsync(ct) is not { IsSignedIn: true, UserId: { } userId })
            return Content("");

        if (await store.FindAsync(userId, k, target.Key, ct) is { } existing)
            return View(new TrackButtonVm(TrackButtonVm.Tracked, TargetKeys.ToDb(k), target.Key, returnUrl, existing.Id, [], 0, 0));
        var count = await store.CountAsync(userId, ct);
        var cap = await mine.CapAsync(userId, ct);
        if (count >= cap)
            return View(new TrackButtonVm(TrackButtonVm.AtCap, TargetKeys.ToDb(k), target.Key, returnUrl, null, [], count, cap));
        return View(new TrackButtonVm(TrackButtonVm.Available, TargetKeys.ToDb(k), target.Key, returnUrl, null, await store.GroupsAsync(userId, ct), count, cap));
    }
}
