using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Services.Abstractions;

/// <summary>
/// Deterministic wall-clock broadcast scheduler for live TV playback and conflict detection.
/// </summary>
public interface IBroadcastScheduleEngine
{
    BroadcastState GetBroadcastState(Channel channel, IReadOnlyList<ScheduleSlot> slots, DateTimeOffset utcNow);

    IReadOnlyList<ScheduleSlot> BuildSequentialSlots(
        Guid channelId,
        IReadOnlyList<VideoItem> videos,
        int startSecondOfDay,
        DaysOfWeekMask daysMask,
        int startingSortOrder = 0);

    IReadOnlyList<SlotOverlapConflict> FindOverlaps(
        IReadOnlyList<ScheduleSlot> existingSlots,
        IReadOnlyList<ScheduleSlot> candidateSlots);
}
