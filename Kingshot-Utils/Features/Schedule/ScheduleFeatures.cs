namespace Kingshot_Utils.Features.Schedule;

/// <summary>Feature access keys (Admin, Feature access) of the schedule page.</summary>
public static class ScheduleFeatures
{
    /// <summary>The schedule page. Its audience starts as the one the old <c>events.calendar</c> setting had (migration 0094), so nothing opens by accident.</summary>
    public const string View = "schedule.view";

    /// <summary>Personal actions on the schedule page (the "Mine" chip, and reminders when they arrive).</summary>
    public const string Personal = "schedule.personal";
}
