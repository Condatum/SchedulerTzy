namespace SchedulerTzy.Web.Data.Entities;

/// <summary>
/// Cached metadata for a YouTube video imported from a playlist or direct link.
/// </summary>
public class VideoItem
{
    public Guid Id { get; set; }

    public string YouTubeVideoId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string ThumbnailUrl { get; set; } = string.Empty;

    public int DurationSeconds { get; set; }

    public string? SourcePlaylistId { get; set; }

    /// <summary>
    /// Creator who imported this record (null for system-seeded demo clips).
    /// </summary>
    public string? OwnerId { get; set; }

    public ApplicationUser? Owner { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ScheduleSlot> Slots { get; set; } = new List<ScheduleSlot>();
}
