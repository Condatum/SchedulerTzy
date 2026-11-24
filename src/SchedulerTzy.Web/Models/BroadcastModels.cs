using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Web.Models;

public sealed record NowPlayingProgram(
    Guid SlotId,
    string YouTubeVideoId,
    string Title,
    string Author,
    string ThumbnailUrl,
    int StartSecondOfDay,
    int DurationSeconds,
    int SeekOffsetSeconds,
    int RemainingSeconds,
    DateTimeOffset SlotStartUtc,
    DateTimeOffset SlotEndUtc);

public sealed record UpcomingProgram(
    Guid SlotId,
    string YouTubeVideoId,
    string Title,
    string ThumbnailUrl,
    int StartSecondOfDay,
    int DurationSeconds,
    DateTimeOffset StartsAtUtc,
    int StartsInSeconds);

public sealed record BroadcastState(
    Guid ChannelId,
    int ChannelNumber,
    string ChannelName,
    string ChannelSlug,
    string TimeZoneId,
    DateTimeOffset ChannelLocalNow,
    bool IsOnAir,
    NowPlayingProgram? NowPlaying,
    UpcomingProgram? UpNext);

public sealed record SlotOverlapConflict(
    ScheduleSlot ExistingSlot,
    ScheduleSlot CandidateSlot,
    DaysOfWeekMask OverlappingDays);

public sealed record ImportedVideoDto(
    string YouTubeVideoId,
    string Title,
    string Author,
    string ThumbnailUrl,
    int DurationSeconds);

public sealed record PlaylistImportResult(
    bool Success,
    string? PlaylistId,
    string SourceTitle,
    IReadOnlyList<ImportedVideoDto> Videos,
    int SkippedCount,
    string? ErrorMessage);

public sealed record EpgSlotDto(
    Guid SlotId,
    Guid ChannelId,
    string YouTubeVideoId,
    string Title,
    string ThumbnailUrl,
    DaysOfWeekMask DaysOfWeekMask,
    int StartSecondOfDay,
    int DurationSeconds);

public sealed record EpgChannelRow(
    Guid ChannelId,
    int ChannelNumber,
    string Name,
    string Slug,
    string Category,
    string TimeZoneId,
    IReadOnlyList<EpgSlotDto> Slots);

public sealed class ChannelFormModel
{
    public int ChannelNumber { get; set; } = 103;
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Entertainment";
    public string TimeZoneId { get; set; } = "Asia/Manila";
    public bool IsPublic { get; set; } = true;
    public string? InitialPlaylistUrl { get; set; }
}

public sealed class PlaylistImportFormModel
{
    public string UrlOrId { get; set; } = string.Empty;
}

public sealed class ScheduleBlockFormModel
{
    public string StartTime { get; set; } = "18:00";
    public DaysOfWeekMask DaysOfWeekMask { get; set; } = DaysOfWeekMask.EveryDay;
    public bool ReplaceOverlaps { get; set; } = true;
    public bool LoopToFillDay { get; set; } = true;
}

public sealed class SingleSlotFormModel
{
    public Guid VideoItemId { get; set; }
    public string StartTime { get; set; } = "20:00:00";
    public int DurationSeconds { get; set; }
    public DaysOfWeekMask DaysOfWeekMask { get; set; } = DaysOfWeekMask.EveryDay;
    public string? CustomTitle { get; set; }
    public bool ReplaceOverlaps { get; set; } = true;
}
