using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// Builds the model of /gift-codes: the list with the visitor's status and every expiry, My panel (through <see cref="IGiftCardBuilder"/>, so Home
/// agrees), the copy texts and each button's allowed state with its reasons (all from <see cref="IEligibility"/>). It reads SQL and stored copies only.
/// </summary>
public sealed class GiftCodePagePlanner(
    GiftCodeStore codes,
    GiftCodePlayers players,
    GiftRedeemService redeem,
    GiftReceiptSeenStore receiptSeen,
    IGiftCardBuilder cards,
    IEligibility eligibility,
    ISettings catalog,
    SafeSiteSettings site,
    IAccessService access,
    TimeProvider time,
    IStringLocalizer<SharedResource> l,
    ILogger<GiftCodePagePlanner> logger
)
{
    /// <summary>The words /gift-codes uses where S1's generic ones are too vague: a linked but unverified player is told what Claim all needs.</summary>
    public static readonly IReadOnlyDictionary<EligibilityReason, string> PageReasonOverrides = new Dictionary<EligibilityReason, string>
    {
        [EligibilityReason.NotVerified] = "GiftCodes.Reason.ClaimAllNotVerified",
    };

    public static GiftCardOptions PageOptions { get; } = new("/gift-codes/claim-all", PageReasonOverrides, "/gift-codes");

    public async Task<GiftCodesPageVm> BuildAsync(GiftPageRequest req, CancellationToken ct)
    {
        var s = await site.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var window = TimeSpan.FromHours(Math.Clamp(s.GiftCodeNewBadgeHours, 0, 720));
        bool IsNew(GiftCode c) => window > TimeSpan.Zero && c.PublishedUtc is { } p && now - p < window;
        var pageSize = await catalog.GetAsync(GiftCodePageSettings.ActivePageSize, ct);
        var copyMax = await catalog.GetAsync(GiftCodePageSettings.CopyAllMax, ct);
        var separator = GiftCodePageSettings.SeparatorText(await catalog.GetAsync(GiftCodePageSettings.CopyAllSeparator, ct));

        var active = await codes.ActivePagedAsync(PageRequest.From(req.Page, pageSize), ct);
        var summary = await codes.ActiveSummaryAsync(ct);
        var newest = await codes.LastPublishedUtcAsync(ct);
        var freshness = new DataStatusVm(
            false,
            newest is { } n ? new DateTimeOffset(DateTime.SpecifyKind(n, DateTimeKind.Utc)) : null,
            null,
            null,
            newest is { } n2 ? (int)Math.Max(0, (now - n2).TotalSeconds) : null
        );

        // "Copy all" copies the whole list (up to the owner's maximum): the page itself when it holds everything, else a read of its own.
        IReadOnlyList<GiftCode> copySet = active.Page == 1 && active.Total <= active.Items.Count
            ? active.Items
            : (await codes.ActivePagedAsync(PageRequest.From(1, copyMax), ct)).Items;
        copySet = copySet.Take(copyMax).ToList();

        var autoRedeem = await access.CanAsync(GiftCodeFeatures.Redeem, ct);
        GiftPanelVm? panel = null;
        IReadOnlyDictionary<long, RedemptionRow> results = new Dictionary<long, RedemptionRow>();
        var statusFailed = false;
        if (autoRedeem)
        {
            try
            {
                (panel, results) = await PanelAsync(req, copySet, active.Items, separator, s.GiftCodeRedeemPageUrl, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Reading the visitor's gift-code status failed; the public list is shown without it");
                statusFailed = true;
            }
        }

        var hasPlayer = panel is { Card.State: GiftPanelState.Registered or GiftPanelState.Paused };
        var showCounts = await catalog.GetAsync(GiftCodePageSettings.ShowClaimCounts, ct);
        var countMin = await catalog.GetAsync(GiftCodePageSettings.ClaimCountMin, ct);
        var counts = showCounts ? await codes.ClaimCountsAsync(active.Items.Select(c => c.Id).ToList(), ct) : new Dictionary<long, long>();
        var soonHours = await catalog.GetAsync(GiftCodePageSettings.ExpirySoonHours, ct);
        var urgentMinutes = await catalog.GetAsync(GiftCodePageSettings.ExpiryUrgentMinutes, ct);
        var checkedHours = await catalog.GetAsync(GiftCodePageSettings.CheckedShowHours, ct);

        // One shared redeem decision for every per-code button (the rule does not depend on the code).
        EligibilityDecision? redeemRule = null;
        if (hasPlayer && panel!.Own)
            redeemRule = await eligibility.EvaluateForAsync(new EligibilityRequest(EligibilityActions.GiftCodesRedeemNow, null), req.Me, ct);
        var pausedNow = autoRedeem && (await redeem.StateAsync(ct)).IsPaused(now);
        var runsPaused = hasPlayer && pausedNow;

        var rows = active
            .Items.Select(c =>
            {
                string? status = hasPlayer ? results.TryGetValue(c.Id, out var r) ? r.Status : "none" : null;
                ActionVm? redeemNow = null;
                if (hasPlayer && !GiftCodeDisplay.IsClaimed(status) && status != "manual")
                    redeemNow = RedeemAction(panel!, c, redeemRule, runsPaused);
                var count = counts.TryGetValue(c.Id, out var k) ? k : (long?)null;
                return new GiftCodeRowVm(
                    c.Id,
                    c.Code,
                    c.ExpiresUtc,
                    c.PublishedUtc ?? c.FirstSeenUtc,
                    IsNew(c),
                    status,
                    GiftCodeDisplay.ToneOf(c.ExpiresUtc, now, soonHours, urgentMinutes),
                    GiftCodeDisplay.CheckSucceeded(c.ExpiryCheckNote) && GiftCodeDisplay.ShowChecked(c.ExpiryCheckedUtc, now, checkedHours) ? c.ExpiryCheckedUtc : null,
                    count is { } n3 && GiftCodeDisplay.ShowClaimCount(n3, showCounts, countMin) ? n3 : null,
                    redeemNow
                );
            })
            .ToList();
        var codesPage = new Paged<GiftCodeRowVm>(rows, active.Page, active.Size, active.Total);

        var pastOpen = req.Open == "past" || req.PastPage is not null;
        Paged<GiftCodeCard>? pastCards = null;
        if (s.GiftCodesShowPast && pastOpen)
        {
            var ended = await codes.PastPagedAsync(PageRequest.From(req.PastPage, s.ListPageSize), ct);
            pastCards = new Paged<GiftCodeCard>(
                ended.Items.Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, false, c.PublishedUtc ?? c.FirstSeenUtc)).ToList(),
                ended.Page,
                ended.Size,
                ended.Total
            );
        }

        var receipts = await ReceiptsAsync(req, panel, now, ct);

        return new GiftCodesPageVm(
            codesPage,
            summary,
            pastCards,
            s.GiftCodesShowPast,
            pastOpen,
            pastCards?.Total,
            s.GiftCodeRedeemPageUrl,
            string.IsNullOrWhiteSpace(s.GiftCodesIntro) ? null : s.GiftCodesIntro,
            autoRedeem,
            freshness
        )
        {
            Panel = panel,
            Notice = req.Notice,
            PollSeconds = s.ClaimPollSeconds,
            RunsPaused = pausedNow,
            StatusFailed = statusFailed,
            OwnerView = req.OwnerView,
            Receipts = receipts,
        };
    }

    /// <summary>
    /// "Claimed for you": the queue's results for the visitor's own player. Not shown to the owner reading someone else's player, to a
    /// visitor without an account (the "seen" mark belongs to the account) or without a registered player. A read that fails hides the panel.
    /// </summary>
    private async Task<GiftReceiptsVm?> ReceiptsAsync(GiftPageRequest req, GiftPanelVm? panel, DateTime now, CancellationToken ct)
    {
        if (panel is not { Own: true, Card: { GovernorId: { } governorId, State: GiftPanelState.Registered or GiftPanelState.Paused } } || req.Me.UserId is not { } userId)
            return null;
        if (!await catalog.GetAsync(GiftCodePageSettings.ReceiptsEnabled, ct))
            return null;
        try
        {
            var shown = await catalog.GetAsync(GiftCodePageSettings.ReceiptsShown, ct);
            var days = await catalog.GetAsync(GiftCodePageSettings.ReceiptsDays, ct);
            var attention = await catalog.GetAsync(GiftCodePageSettings.ReceiptsIncludeAttention, ct);
            var items = await redeem.ReceiptsAsync(governorId, now.AddDays(-days), shown, attention, ct);
            var seen = await receiptSeen.GetAsync(userId, ct);
            return new GiftReceiptsVm(items.Select(r => new GiftReceiptVm(r.Code, r.AtUtc, r.NeedsPlayer, seen is null || r.AtUtc > seen)).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Reading the visitor's gift-code receipts failed; the panel is left out");
            return null;
        }
    }

    private async Task<(GiftPanelVm Panel, IReadOnlyDictionary<long, RedemptionRow> Results)> PanelAsync(
        GiftPageRequest req,
        IReadOnlyList<GiftCode> copySet,
        IReadOnlyList<GiftCode> pageItems,
        string separator,
        string redeemUrl,
        CancellationToken ct
    )
    {
        GiftCardVm card;
        GiftCodePlayer? player;
        if (req.OwnerView && req.GovernorId is { } other)
        {
            // The owner reading someone else's player: no eligibility is asked (the owner may act on any ID), and Claim all is not theirs to press.
            player = await players.GetAsync(other, ct);
            var (claimed, total) = await redeem.ClaimProgressAsync(other, ct);
            var state = player is null ? GiftPanelState.NotRegistered : player.Paused ? GiftPanelState.Paused : GiftPanelState.Registered;
            var off = new ActionVm(l["GiftCodes.ClaimAll.Plain"].Value, "/gift-codes/claim-all", false, [], EligibilityStep.None);
            card = new GiftCardVm(state, other, player?.Nickname, (int)total, (int)claimed, null, null, off, req.OwnerRun) { PausedReason = player?.Paused == true ? player.PausedReason ?? "owner" : null };
        }
        else
        {
            card = await cards.BuildAsync(req.Me, PageOptions, ct);
            player = card.GovernorId is { } g && card.State is GiftPanelState.Registered or GiftPanelState.Paused ? await players.GetAsync(g, ct) : null;
        }

        IReadOnlyDictionary<long, RedemptionRow> results = new Dictionary<long, RedemptionRow>();
        var registered = card.State is GiftPanelState.Registered or GiftPanelState.Paused;
        if (registered && card.GovernorId is { } governorId)
        {
            var ids = copySet.Select(c => c.Id).Concat(pageItems.Select(c => c.Id)).Distinct().ToList();
            results = (await redeem.ResultsForAsync(governorId, ids, ct)).ToDictionary(r => r.CodeId);
        }

        var copyAll = GiftCodeDisplay.Join(copySet.Select(c => c.Code), copySet.Count, separator);
        var unclaimed = registered ? copySet.Where(c => !(results.TryGetValue(c.Id, out var r) && GiftCodeDisplay.IsClaimed(r.Status))).ToList() : [];

        ActionVm? register = null;
        var canRegister = req.Own && card.GovernorId is not null && (card.State == GiftPanelState.NotRegistered || player?.PausedReason == GiftRedeemService.PlayerPausedReregister);
        if (canRegister)
        {
            var label = l[card.State == GiftPanelState.NotRegistered ? "GiftCodes.Me.Register" : "GiftCodes.Me.TurnOn"].Value;
            var decision = await eligibility.EvaluateForAsync(new EligibilityRequest(EligibilityActions.GiftCodesRegister, null), req.Me, ct);
            register = ActionVm.For(label, "/gift-codes/me/register", decision, null, null, null, "register", null, "/gift-codes", null, "data-me-register-button");
        }

        var panel = new GiftPanelVm(
            card,
            req.Own,
            player,
            register,
            canRegister,
            copyAll,
            copySet.Count,
            GiftCodeDisplay.Join(unclaimed.Select(c => c.Code), unclaimed.Count, separator),
            unclaimed.Count,
            redeemUrl
        );
        return (panel, results);
    }

    private ActionVm RedeemAction(GiftPanelVm panel, GiftCode code, EligibilityDecision? rule, bool runsPaused)
    {
        var data = new List<ActionReason>();
        if (panel.Card.State == GiftPanelState.Paused)
            data.Add(new ActionReason("GiftCodes.Reason.PlayerPaused", $"GiftCodes.Me.Paused.{panel.Card.PausedReason ?? "owner"}", true));
        if (runsPaused)
            data.Add(new ActionReason("GiftCodes.Reason.RunsPaused"));
        if (panel.Card.Run is { Active: true })
            data.Add(new ActionReason("GiftCodes.Reason.RunActive"));
        var fields = new Dictionary<string, string>
        {
            ["governorId"] = panel.Card.GovernorId ?? "",
            ["codeId"] = code.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var label = l["GiftCodes.Me.RedeemNow"].Value;
        var allowedRule = rule ?? new EligibilityDecision(true, [], EligibilityStep.None, false, panel.Card.GovernorId ?? "");
        return ActionVm.For(label, "/gift-codes/me/redeem", allowedRule, data, fields, null, "redeem-" + code.Id, null, "/gift-codes", "glass", "data-me-redeem");
    }
}
