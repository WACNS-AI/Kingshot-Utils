using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Verification;

/// <summary>
/// The rename check's reads (spec section 7): one live <c>GET /players/{id}</c> per press of Check. The first call of an attempt is charged;
/// the follow-up within ten minutes is free on the MightPulse side, but the plan does not rely on it and assumes
/// <c>verify.rename.charged_per_attempt</c> charged calls per attempt. Switching <c>verify.rename.enabled</c> on shows the quota check.
/// </summary>
public sealed class VerificationQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "verify.rename";
    public string LabelKey => "Quota.Consumer.VerifyRename";
    public string EnabledSettingKey => VerifySettings.RenameEnabled.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Verify];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var attempts = ctx.Settings.Get(VerifySettings.PlanAttemptsPerDay);
        var charged = ctx.Settings.Get(VerifySettings.ChargedPerAttempt);
        return
        [
            new QuotaLine(
                QuotaKinds.Endpoint("player"),
                "max_age=60",
                "Admin.Quota.Freq.WhenUserChecks",
                (double)(attempts * charged),
                CostClass.Charged,
                1,
                false,
                "player"
            ),
        ];
    }
}
