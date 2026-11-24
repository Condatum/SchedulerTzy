using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Services.Abstractions;

/// <summary>
/// Application service managing channels, imported video library records, and scheduled time slots.
/// </summary>
public interface IChannelStudioService
{
    Task<IReadOnlyList<Channel>> GetPublicChannelsAsync(CancellationToken ct = default);

    Task<Channel?> GetChannelWithScheduleBySlugAsync(string slug, CancellationToken ct = default);

    Task<Channel?> GetChannelForEditorAsync(Guid channelId, string userId, CancellationToken ct = default);

    Task<IReadOnlyList<Channel>> GetOwnedChannelsAsync(string userId, CancellationToken ct = default);

    Task<Channel> CreateChannelAsync(string ownerId, ChannelFormModel form, CancellationToken ct = default);

    Task<Channel> UpdateChannelAsync(Guid channelId, string ownerId, ChannelFormModel form, CancellationToken ct = default);

    Task<IReadOnlyList<VideoItem>> UpsertImportedVideosAsync(
        IReadOnlyList<ImportedVideoDto> dtos,
        string? playlistId,
        string? ownerId = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<VideoItem>> GetRecentVideosAsync(
        string? ownerId = null,
        int limit = 50,
        CancellationToken ct = default);

    Task<(bool Success, string? Error, int ScheduledCount)> SchedulePlaylistBlockAsync(
        Guid channelId,
        string ownerId,
        IReadOnlyList<Guid> videoItemIds,
        int startSecondOfDay,
        DaysOfWeekMask daysMask,
        bool replaceOverlaps,
        bool loopToFillDay = false,
        CancellationToken ct = default);

    Task<(bool Success, string? Error)> AddSingleSlotAsync(
        Guid channelId,
        string ownerId,
        SingleSlotFormModel form,
        bool replaceOverlaps,
        CancellationToken ct = default);

    Task DeleteSlotAsync(Guid channelId, Guid slotId, string ownerId, CancellationToken ct = default);

    Task ClearChannelScheduleAsync(Guid channelId, string ownerId, CancellationToken ct = default);
}
