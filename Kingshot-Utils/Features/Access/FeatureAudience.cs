namespace Kingshot_Utils.Features.Access;

/// <summary>Who a feature is for, from least to most open. The order is the order of the admin level dropdown.</summary>
public enum AudienceLevel
{
    Off,
    Owner,
    Officer,
    Verified,
    SignedIn,
    Preview,
    Everyone,
}

/// <summary>
/// One parsed audience: <c>level [ "|" "plan:" planKey ]</c>. The plan suffix means "or a user whose effective plan rank is at least
/// that plan's". A bare legacy <c>plan:&lt;key&gt;</c> reads as <c>owner|plan:&lt;key&gt;</c> (<see cref="Legacy"/>).
/// </summary>
public sealed record FeatureAudience(AudienceLevel Level, string? PlanKey = null, bool Legacy = false)
{
    public static FeatureAudience OwnerOnly { get; } = new(AudienceLevel.Owner);

    /// <summary>The string stored for this audience. A legacy <c>plan:x</c> keeps its old spelling.</summary>
    public string Canonical =>
        Legacy || (Level == AudienceLevel.Owner && PlanKey is not null) ? Audiences.Plan(PlanKey!)
        : PlanKey is null ? Audiences.NameOf(Level)
        : Audiences.NameOf(Level) + Audiences.PlanSeparator + Audiences.Plan(PlanKey);

    /// <summary>Parses the grammar. Not valid: an unknown level, a plan suffix on <c>off</c> or <c>owner</c> (the owner-plus-plan audience is written as the bare legacy <c>plan:key</c>), an empty or odd plan key, spaces, wrong case, more than 120 characters.</summary>
    public static bool TryParse(string? text, out FeatureAudience audience)
    {
        audience = OwnerOnly;
        if (string.IsNullOrEmpty(text) || text.Length > Audiences.MaxLength)
        {
            return false;
        }

        if (Audiences.PlanKeyOf(text) is { } legacyKey)
        {
            if (!ValidPlanKey(legacyKey))
            {
                return false;
            }

            audience = new FeatureAudience(AudienceLevel.Owner, legacyKey, Legacy: true);
            return true;
        }

        var bar = text.IndexOf(Audiences.PlanSeparator, StringComparison.Ordinal);
        var levelText = bar < 0 ? text : text[..bar];
        if (!Audiences.TryLevel(levelText, out var level))
        {
            return false;
        }

        if (bar < 0)
        {
            audience = new FeatureAudience(level);
            return true;
        }

        if (level is AudienceLevel.Off or AudienceLevel.Owner || Audiences.PlanKeyOf(text[(bar + 1)..]) is not { } planKey || !ValidPlanKey(planKey))
        {
            return false;
        }

        audience = new FeatureAudience(level, planKey);
        return true;
    }

    /// <summary>Like <see cref="TryParse"/>, but a value that cannot be read is owner-only (fails closed).</summary>
    public static FeatureAudience ParseOrOwner(string? text) => TryParse(text, out var a) ? a : OwnerOnly;

    private static bool ValidPlanKey(string key) => key.Length > 0 && key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');
}
