namespace Kingshot_Utils.Features.Feedback;

public static class FeedbackServiceCollectionExtensions
{
    /// <summary>Feedback (stage 1): the "Was this useful?" counters on verdict lines, the members' notes, and the hourly purge. Makes no API call.</summary>
    public static IServiceCollection AddFeedback(this IServiceCollection services)
    {
        services.AddSingleton<VerdictFeedbackStore>();
        services.AddSingleton<UserFeedbackStore>();
        services.AddSingleton<FeedbackService>();
        services.AddHostedService<FeedbackPurgeJob>();
        return services;
    }
}
