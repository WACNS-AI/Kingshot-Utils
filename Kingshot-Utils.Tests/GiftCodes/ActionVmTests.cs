using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Eligibility;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>How an action takes its allowed state, its reasons and its next step from an S1 decision plus data-state reasons. No database.</summary>
public class ActionVmTests
{
    private static EligibilityDecision Refused(EligibilityStep step, params EligibilityReason[] reasons) =>
        new(false, reasons, step, false, "123456789");

    private static readonly EligibilityDecision Allowed = new(true, [], EligibilityStep.None, false, "123456789");

    [Fact]
    public void An_allowed_decision_with_no_data_reason_is_on()
    {
        var vm = ActionVm.For("Claim all", "/gift-codes/claim-all", Allowed);

        Assert.True(vm.Allowed);
        Assert.Empty(vm.Reasons);
        Assert.Equal(EligibilityStep.None, vm.NextStep);
    }

    [Fact]
    public void A_data_state_reason_turns_an_allowed_decision_off_without_a_next_step()
    {
        var vm = ActionVm.For("Claim all", "/gift-codes/claim-all", Allowed, [new ActionReason("GiftCodes.Reason.RunActive")]);

        Assert.False(vm.Allowed);
        Assert.Equal(["GiftCodes.Reason.RunActive"], vm.Reasons.Select(r => r.Key));
        Assert.Equal(EligibilityStep.None, vm.NextStep); // nothing to fix on the account
    }

    [Fact]
    public void Eligibility_reasons_lead_and_the_next_step_comes_from_the_decision()
    {
        var vm = ActionVm.For(
            "Claim all",
            "/gift-codes/claim-all",
            Refused(EligibilityStep.Verify, EligibilityReason.NotVerified),
            [new ActionReason("GiftCodes.Reason.NothingToClaim")]
        );

        Assert.False(vm.Allowed);
        Assert.Equal(["Eligibility.Reason.NotVerified", "GiftCodes.Reason.NothingToClaim"], vm.Reasons.Select(r => r.Key));
        Assert.Equal(EligibilityStep.Verify, vm.NextStep);
    }

    [Fact]
    public void A_caller_override_swaps_one_reasons_text_and_leaves_the_rest()
    {
        var overrides = new Dictionary<EligibilityReason, string> { [EligibilityReason.NotVerified] = "GiftCodes.Reason.ClaimAllNotVerified" };
        var vm = ActionVm.For(
            "Claim all",
            "/gift-codes/claim-all",
            Refused(EligibilityStep.Verify, EligibilityReason.NotVerified, EligibilityReason.ActionOff),
            null,
            null,
            overrides
        );

        Assert.Equal("GiftCodes.Reason.ClaimAllNotVerified", vm.TextOf(vm.Reasons[0]).Key);
        Assert.Equal("Eligibility.Reason.ActionOff", vm.TextOf(vm.Reasons[1]).Key);
    }

    [Fact]
    public void Another_caller_can_word_the_same_reason_its_own_way()
    {
        var decision = Refused(EligibilityStep.Verify, EligibilityReason.NotVerified);
        var page = ActionVm.For("Claim all", "/gift-codes/claim-all", decision, null, null, new Dictionary<EligibilityReason, string> { [EligibilityReason.NotVerified] = "GiftCodes.Reason.ClaimAllNotVerified" });
        var home = ActionVm.For("Claim", "/home/claim", decision, null, null, new Dictionary<EligibilityReason, string> { [EligibilityReason.NotVerified] = "Home.Gift.Reason.NotVerified" });
        var plain = ActionVm.For("Claim", "/home/claim", decision);

        Assert.Equal("GiftCodes.Reason.ClaimAllNotVerified", page.TextOf(page.Reasons[0]).Key);
        Assert.Equal("Home.Gift.Reason.NotVerified", home.TextOf(home.Reasons[0]).Key);
        Assert.Equal("Eligibility.Reason.NotVerified", plain.TextOf(plain.Reasons[0]).Key);
    }

    [Fact]
    public void A_data_state_reason_ignores_overrides_and_keeps_its_argument()
    {
        var paused = new ActionReason("GiftCodes.Reason.PlayerPaused", "GiftCodes.Me.Paused.owner", true);
        var vm = ActionVm.For("Claim all", "/x", Allowed, [paused], null, new Dictionary<EligibilityReason, string> { [EligibilityReason.NotVerified] = "Other.Key" });

        var (key, arg, argIsKey) = vm.TextOf(vm.Reasons[0]);

        Assert.Equal(("GiftCodes.Reason.PlayerPaused", "GiftCodes.Me.Paused.owner", true), (key, arg, argIsKey));
    }

    [Fact]
    public void A_role_or_kingdom_reason_carries_its_argument()
    {
        var decision = new EligibilityDecision(false, [EligibilityReason.RoleTooLow, EligibilityReason.OutOfScopeKingdom], EligibilityStep.ContactOfficer, false, "1", MinRole: 4, ScopeKid: 1234);

        var vm = ActionVm.For("Do it", "/x", decision);

        Assert.Equal("4", vm.Reasons[0].Arg);
        Assert.Equal("1234", vm.Reasons[1].Arg);
    }

    [Fact]
    public void Every_reason_remembers_which_s1_reason_it_came_from()
    {
        var vm = ActionVm.For("Do it", "/x", Refused(EligibilityStep.SignIn, EligibilityReason.SignedOut), [new ActionReason("GiftCodes.Reason.NotRegistered")]);

        Assert.Equal(EligibilityReason.SignedOut, vm.Reasons[0].Source);
        Assert.Null(vm.Reasons[1].Source);
    }
}
