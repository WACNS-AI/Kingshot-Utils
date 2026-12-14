namespace Kingshot_Utils.Features.Feedback;

/// <summary>The feature keys of feedback (audiences on the Feature access page; defaults in <see cref="Access.FeatureCatalog"/>).</summary>
public static class FeedbackFeatures
{
    /// <summary>The "Was this useful?" prompt under verdict lines.</summary>
    public const string Verdicts = "insights.feedback";

    /// <summary>The footer "Feedback" link and the page where a member writes a note.</summary>
    public const string Send = "feedback.send";
}
