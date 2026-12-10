using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// "How do my codes stand" for one visitor, built from SQL and stored copies only (no MightPulse call, so it is safe under
/// <c>StoredOnly</c>). One builder serves /gift-codes (My panel) and Home, so the two pages cannot disagree.
/// </summary>
public interface IGiftCardBuilder
{
    Task<GiftCardVm> BuildAsync(MeContext me, GiftCardOptions options, CancellationToken ct = default);
}

public sealed class GiftCardBuilder(
    IEligibility eligibility,
    GiftCodePlayers players,
    GiftRedeemService redeem,
    GiftCodeStore codes,
    HomeClaimService claim,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    IStringLocalizer<SharedResource> l
) : IGiftCardBuilder
{
    /// <summary>The most codes the card counts as claimable (the store's own bound).</summary>
    private const int CountCap = 100;

    public async Task<GiftCardVm> BuildAsync(MeContext me, GiftCardOptions options, CancellationToken ct = default)
    {
        var s = await siteSettings.GetAsync(ct).ConfigureAwait(false);
        var now = time.GetUtcNow();

        // The S1 rule first, for the visitor's own player; the data-state checks follow in a fixed order.
        var decision = await eligibility
            .EvaluateForAsync(new EligibilityRequest(EligibilityActions.GiftCodesClaimAll, null), me, ct)
            .ConfigureAwait(false);

        var (activeTotal, newest) = await codes.ActiveHeadAsync(1, ct).ConfigureAwait(false);
        var head = newest.Count > 0 ? new GiftCodeHead(newest[0].Code, newest[0].ExpiresUtc, newest[0].PublishedUtc) : null;
        var active = (int)Math.Min(activeTotal, int.MaxValue);
        var label = l["GiftCodes.ClaimAll.Plain"].Value;

        if (me.Visitor == MeVisitor.Anonymous || me.UserId is null)
        {
            var off = ActionVm.For(label, options.FormAction, decision, null, null, options.ReasonOverrides, "claim-all", null, options.ReturnUrl, null, "data-claim-all");
            return new GiftCardVm(GiftPanelState.SignedOut, null, null, active, 0, head, null, off, null) { MaxPerRun = s.HomeClaimMaxCodes };
        }
        if (me.Governor is not { } governor)
        {
            var off = ActionVm.For(label, options.FormAction, decision, null, null, options.ReasonOverrides, "claim-all", null, options.ReturnUrl, null, "data-claim-all");
            // A claim run belongs to the signed-in user, not to a linked player: the card keeps following it.
            var userRun = await RunAsync(me.UserId, now, ct).ConfigureAwait(false);
            return new GiftCardVm(GiftPanelState.NoPlayer, null, null, active, 0, head, null, off, userRun) { MaxPerRun = s.HomeClaimMaxCodes };
        }

        var player = await players.GetAsync(governor.GovernorId, ct).ConfigureAwait(false);
        var name = player?.Nickname ?? governor.Nickname;
        var run = await RunAsync(me.UserId, now, ct).ConfigureAwait(false);
        if (player is null)
        {
            var reasons = new List<ActionReason> { new("GiftCodes.Reason.NotRegistered") };
            var off = ActionVm.For(label, options.FormAction, decision, reasons, null, options.ReasonOverrides, "claim-all", null, options.ReturnUrl, null, "data-claim-all");
            return new GiftCardVm(GiftPanelState.NotRegistered, governor.GovernorId, name, active, 0, head, null, off, run) { MaxPerRun = s.HomeClaimMaxCodes };
        }

        var (claimed, _) = await redeem.ClaimProgressAsync(governor.GovernorId, ct).ConfigureAwait(false);
        var unclaimed = await codes.ActiveUnredeemedAsync(governor.GovernorId, CountCap, ct).ConfigureAwait(false);
        var soonest = unclaimed.Where(c => c.ExpiresUtc is not null).Select(c => c.ExpiresUtc!.Value).DefaultIfEmpty().Min();
        var soonestOffset = soonest == default ? (DateTimeOffset?)null : new DateTimeOffset(DateTime.SpecifyKind(soonest, DateTimeKind.Utc));
        var cap = Math.Max(0, s.HomeClaimMaxCodes);
        var count = cap > 0 ? Math.Min(unclaimed.Count, cap) : unclaimed.Count;

        // Data state, in the order the spec lists it: registered, player not paused, runs not paused, something to claim, no run going.
        var data = new List<ActionReason>();
        if (player.Paused)
            data.Add(new ActionReason("GiftCodes.Reason.PlayerPaused", $"GiftCodes.Me.Paused.{player.PausedReason ?? "owner"}", true));
        if ((await redeem.StateAsync(ct).ConfigureAwait(false)).IsPaused(now.UtcDateTime))
            data.Add(new ActionReason("GiftCodes.Reason.RunsPaused"));
        if (unclaimed.Count == 0)
            data.Add(new ActionReason("GiftCodes.Reason.NothingToClaim"));
        if (run is { Active: true })
            data.Add(new ActionReason("GiftCodes.Reason.RunActive"));

        var claimLabel = unclaimed.Count == 0 ? label : l["GiftCodes.ClaimAll", count.ToString(CultureInfo.CurrentCulture)].Value;
        var claimAll = ActionVm.For(claimLabel, options.FormAction, decision, data, null, options.ReasonOverrides, "claim-all", null, options.ReturnUrl, null, "data-claim-all");
        var state = player.Paused ? GiftPanelState.Paused : GiftPanelState.Registered;
        return new GiftCardVm(state, governor.GovernorId, name, active, (int)Math.Min(claimed, int.MaxValue), head, soonestOffset, claimAll, run)
        {
            ToClaim = count,
            MaxPerRun = cap,
            PausedReason = player.Paused ? player.PausedReason ?? "owner" : null,
        };
    }

    private async Task<ClaimRunVm?> RunAsync(long? userId, DateTimeOffset now, CancellationToken ct)
    {
        if (await claim.RecentRunAsync(userId, now, ct).ConfigureAwait(false) is not { } run)
            return null;
        var done = run.Codes.Count(c => c.Result is not null);
        return new ClaimRunVm(run.Id, run.Status, run.Active, done, run.Codes.Count, run.Active ? null : run.Totals);
    }
}
