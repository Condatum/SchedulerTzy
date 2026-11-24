namespace SchedulerTzy.Web.Data.Entities;

/// <summary>
/// A fixed wall-clock broadcast slot assigning a video to a channel on specific days of the week.
/// </summary>
public class ScheduleSlot
{
    public Guid Id { get; set; }

    public Guid ChannelId { get; set; }

    public Channel? Channel { get; set; }

    public Guid VideoItemId { get; set; }

    public VideoItem? VideoItem { get; set; }

    public DaysOfWeekMask DaysOfWeekMask { get; set; } = DaysOfWeekMask.EveryDay;

    /// <summary>
    /// Start offset from midnight in the channel's timezone (0..86399).
    /// </summary>
    public int StartSecondOfDay { get; set; }

    /// <summary>
    /// Allotted broadcast slot length in seconds (usually matches VideoItem.DurationSeconds).
    /// </summary>
    public int DurationSeconds { get; set; }

    public string? CustomTitle { get; set; }

    public int SortOrder { get; set; }
}
