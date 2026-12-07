using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>A refused or unauthorized call must show its real notice, not a "busy" saved copy. No database needed.</summary>
public class SavedCopyPolicyRefusalTests
{
    [Theory]
    [InlineData(MightPulseStatus.Forbidden, "locally_refused")]
    [InlineData(MightPulseStatus.Forbidden, "mighty_required")]
    [InlineData(MightPulseStatus.Forbidden, null)]
    [InlineData(MightPulseStatus.Unauthorized, "http_401")]
    [InlineData(MightPulseStatus.Unauthorized, null)]
    public void A_refusal_or_unauthorized_answer_is_not_a_saved_copy_reason(MightPulseStatus status, string? code) =>
        Assert.Null(SavedCopyPolicy.ReasonFor(status, code));

    [Theory]
    [InlineData(MightPulseStatus.Unavailable, "http_503")]
    [InlineData(MightPulseStatus.LookupFailed, null)]
    public void Other_failures_still_become_busy(MightPulseStatus status, string? code) =>
        Assert.Equal(SavedCopyPolicy.Busy, SavedCopyPolicy.ReasonFor(status, code));
}
