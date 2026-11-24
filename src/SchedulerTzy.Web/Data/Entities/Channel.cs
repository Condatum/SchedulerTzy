namespace SchedulerTzy.Web.Data.Entities;

/// <summary>
/// A programmable TV network channel anchored to a specific IANA timezone clock.
/// </summary>
public class Channel
{
    public Guid Id { get; set; }

    public int ChannelNumber { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Category { get; set; } = "General";

    public string TimeZoneId { get; set; } = "Asia/Manila";

    public bool IsPublic { get; set; } = true;

    public string? OwnerId { get; set; }

    public ApplicationUser? Owner { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ScheduleSlot> Slots { get; set; } = new List<ScheduleSlot>();
}
