using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.Feedback;

/// <summary>Model of <c>K/_VerdictFeedback</c>: one "Was this useful?" prompt for one verdict line. <see cref="Surface"/> and <see cref="VerdictKey"/> come from <see cref="FeedbackCatalog"/>.</summary>
public sealed record VerdictFeedbackVm(string Surface, string VerdictKey);

public static class VerdictFeedbackGate
{
    private const string ItemsKey = "ks-verdict-feedback-allowed";

    /// <summary>
    /// Whether this visitor may see the prompt (<c>insights.feedback</c>). Asked once per request, however many verdict lines the page draws
    /// (the answer is kept in <c>HttpContext.Items</c>), so a page with several lines pays for one gate check.
    /// </summary>
    public static async Task<bool> AllowedAsync(HttpContext context)
    {
        if (context.Items[ItemsKey] is bool known)
            return known;
        var allowed = await context.RequestServices.GetRequiredService<IAccessService>().CanAsync(FeedbackFeatures.Verdicts, context.RequestAborted);
        context.Items[ItemsKey] = allowed;
        return allowed;
    }

    /// <summary>The page the visitor is on as a local address, for the no-script redirect.</summary>
    public static string ReturnUrl(HttpContext context) => context.Request.PathBase + context.Request.Path + context.Request.QueryString;
}

public static class VerdictFeedbackKeys
{
    /// <summary>
    /// The verdict kind a KvK matchup's one sentence is rated by: its tally part (the headline: leads, trails, level, started, finished), else the
    /// first part. Null when the sentence is not drawn (verdicts off, nothing to say).
    /// </summary>
    public static string? ForKvk(Kvk.KvkVerdictVm? verdict, bool verdictsOn) =>
        !verdictsOn || verdict is null || verdict.IsEmpty ? null : (verdict.Parts.FirstOrDefault(p => p.Id == Kvk.KvkVerdictBuilder.TallyId) ?? verdict.Parts[0]).TextKey;
}
