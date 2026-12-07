using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SchedulerTzy.Web.Data;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services.Abstractions;

namespace SchedulerTzy.Web.Services;

/// <summary>
/// Thread-safe Blazor Server studio service managing channels, imported video metadata, and broadcast schedule slots.
/// </summary>
public sealed class ChannelStudioService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IBroadcastScheduleEngine scheduleEngine) : IChannelStudioService
{
    private const int SecondsPerDay = 86_400;
    private static readonly string[] SupportedTimeFormats = ["HH:mm:ss", "HH:mm", "H:mm:ss", "H:mm"];

    public async Task<IReadOnlyList<Channel>> GetPublicChannelsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Channels
            .AsNoTracking()
            .Where(c => c.IsPublic)
            .OrderBy(c => c.ChannelNumber)
            .ToListAsync(ct);
    }

    public async Task<Channel?> GetChannelWithScheduleBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        var normalizedSlug = slug.Trim().ToLowerInvariant();
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Channels
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Slots.OrderBy(s => s.StartSecondOfDay).ThenBy(s => s.SortOrder))
            .ThenInclude(s => s.VideoItem)
            .FirstOrDefaultAsync(c => c.Slug == normalizedSlug, ct);
    }

    public async Task<Channel?> GetChannelForEditorAsync(Guid channelId, string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var channel = await db.Channels
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Slots.OrderBy(s => s.StartSecondOfDay).ThenBy(s => s.SortOrder))
            .ThenInclude(s => s.VideoItem)
            .FirstOrDefaultAsync(c => c.Id == channelId, ct);

        if (channel is null || !string.Equals(channel.OwnerId, userId, StringComparison.Ordinal))
        {
            return null;
        }

        return channel;
    }

    public async Task<IReadOnlyList<Channel>> GetOwnedChannelsAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Array.Empty<Channel>();
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Channels
            .AsNoTracking()
            .Where(c => c.OwnerId == userId)
            .OrderBy(c => c.ChannelNumber)
            .ToListAsync(ct);
    }

    public async Task<Channel> CreateChannelAsync(string ownerId, ChannelFormModel form, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(form);

        var (name, slug, category, timeZoneId) = ValidateAndNormalizeChannelForm(form);
        var description = (form.Description ?? string.Empty).Trim();

        return await ExecuteInTransactionAsync(async (db, tx, token) =>
        {
            await EnsureChannelUniquenessAsync(db, form.ChannelNumber, slug, excludeChannelId: null, token);

            var channel = new Channel
            {
                Id = Guid.NewGuid(),
                ChannelNumber = form.ChannelNumber,
                Name = name,
                Slug = slug,
                Description = description,
                Category = category,
                TimeZoneId = timeZoneId,
                IsPublic = form.IsPublic,
                OwnerId = ownerId,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            db.Channels.Add(channel);
            try
            {
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                throw new InvalidOperationException(
                    $"Channel number {form.ChannelNumber} or slug '{slug}' is already in use.", ex);
            }

            return channel;
        }, ct);
    }

    public async Task<Channel> UpdateChannelAsync(Guid channelId, string ownerId, ChannelFormModel form, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(form);

        var (name, slug, category, timeZoneId) = ValidateAndNormalizeChannelForm(form);
        var description = (form.Description ?? string.Empty).Trim();

        return await ExecuteInTransactionAsync(async (db, tx, token) =>
        {
            var channel = await GetOwnedChannelAsync(db, channelId, ownerId, includeSlots: false, token);
            await EnsureChannelUniquenessAsync(db, form.ChannelNumber, slug, excludeChannelId: channelId, token);

            channel.ChannelNumber = form.ChannelNumber;
            channel.Name = name;
            channel.Slug = slug;
            channel.Description = description;
            channel.Category = category;
            channel.TimeZoneId = timeZoneId;
            channel.IsPublic = form.IsPublic;

            try
            {
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                throw new InvalidOperationException(
                    $"Channel number {form.ChannelNumber} or slug '{slug}' is already in use.", ex);
            }

            return channel;
        }, ct);
    }

    public async Task<IReadOnlyList<VideoItem>> UpsertImportedVideosAsync(
        IReadOnlyList<ImportedVideoDto> dtos,
        string? playlistId,
        string? ownerId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dtos);

        if (dtos.Count == 0)
        {
            return Array.Empty<VideoItem>();
        }

        var normalizedOwnerId = string.IsNullOrWhiteSpace(ownerId) ? null : ownerId.Trim();
        var normalizedYtIds = dtos
            .Select(d => Clamp(d.YouTubeVideoId.Trim(), 32))
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (normalizedYtIds.Count == 0)
        {
            return Array.Empty<VideoItem>();
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var existingItems = await db.VideoItems
            .Where(v => v.OwnerId == normalizedOwnerId && normalizedYtIds.Contains(v.YouTubeVideoId))
            .ToListAsync(ct);

        var itemsByYtId = new Dictionary<string, VideoItem>(StringComparer.Ordinal);
        foreach (var existing in existingItems)
        {
            itemsByYtId.TryAdd(existing.YouTubeVideoId, existing);
        }

        var normalizedPlaylistId = string.IsNullOrWhiteSpace(playlistId) ? null : playlistId.Trim();
        var results = new List<VideoItem>(normalizedYtIds.Count);
        var seenInBatch = new HashSet<string>(StringComparer.Ordinal);

        foreach (var dto in dtos)
        {
            var ytId = Clamp(dto.YouTubeVideoId.Trim(), 32);
            if (string.IsNullOrEmpty(ytId))
            {
                continue;
            }

            var title = Clamp(string.IsNullOrWhiteSpace(dto.Title) ? ytId : dto.Title.Trim(), 250);
            var author = Clamp(dto.Author?.Trim() ?? string.Empty, 150);
            var thumbnailUrl = Clamp(
                string.IsNullOrWhiteSpace(dto.ThumbnailUrl)
                    ? $"https://i.ytimg.com/vi/{ytId}/hqdefault.jpg"
                    : dto.ThumbnailUrl.Trim(),
                500);

            if (itemsByYtId.TryGetValue(ytId, out var item))
            {
                item.Title = title;
                item.Author = author;
                item.ThumbnailUrl = thumbnailUrl;
                if (dto.DurationSeconds > 0)
                {
                    item.DurationSeconds = dto.DurationSeconds;
                }

                if (normalizedPlaylistId is not null)
                {
                    item.SourcePlaylistId = normalizedPlaylistId;
                }
            }
            else
            {
                item = new VideoItem
                {
                    Id = Guid.NewGuid(),
                    YouTubeVideoId = ytId,
                    Title = title,
                    Author = author,
                    ThumbnailUrl = thumbnailUrl,
                    DurationSeconds = Math.Max(1, dto.DurationSeconds),
                    SourcePlaylistId = normalizedPlaylistId,
                    OwnerId = normalizedOwnerId,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                };

                db.VideoItems.Add(item);
                itemsByYtId[ytId] = item;
            }

            if (seenInBatch.Add(ytId))
            {
                results.Add(item);
            }
        }

        await db.SaveChangesAsync(ct);
        return results;
    }

    public async Task<IReadOnlyList<VideoItem>> GetRecentVideosAsync(
        string? ownerId = null,
        int limit = 50,
        CancellationToken ct = default)
    {
        if (limit <= 0)
        {
            return Array.Empty<VideoItem>();
        }

        var normalizedOwnerId = string.IsNullOrWhiteSpace(ownerId) ? null : ownerId.Trim();
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var scopedQuery = db.VideoItems
            .AsNoTracking()
            .Where(v => normalizedOwnerId == null
                ? v.OwnerId == null
                : v.OwnerId == normalizedOwnerId || v.OwnerId == null);

        var isSqlite = db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
        if (!isSqlite)
        {
            return await scopedQuery
                .OrderByDescending(v => normalizedOwnerId != null && v.OwnerId == normalizedOwnerId)
                .ThenByDescending(v => v.CreatedAtUtc)
                .ThenBy(v => v.Title)
                .Take(limit)
                .ToListAsync(ct);
        }

        // Sort client-side for SQLite test providers because SQLite cannot ORDER BY DateTimeOffset directly.
        var scoped = await scopedQuery.ToListAsync(ct);
        return scoped
            .OrderByDescending(v => v.OwnerId == normalizedOwnerId && normalizedOwnerId != null)
            .ThenByDescending(v => v.CreatedAtUtc)
            .ThenBy(v => v.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    public async Task<(bool Success, string? Error, int ScheduledCount)> SchedulePlaylistBlockAsync(
        Guid channelId,
        string ownerId,
        IReadOnlyList<Guid> videoItemIds,
        int startSecondOfDay,
        DaysOfWeekMask daysMask,
        bool replaceOverlaps,
        bool loopToFillDay = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(videoItemIds);

        if (videoItemIds.Count == 0)
        {
            return (false, "Select at least one video to schedule.", 0);
        }

        if (daysMask == DaysOfWeekMask.None)
        {
            return (false, "Select at least one broadcast day.", 0);
        }

        if (startSecondOfDay < 0 || startSecondOfDay >= SecondsPerDay)
        {
            return (false, "Start time must be between 00:00:00 and 23:59:59.", 0);
        }

        var distinctIds = videoItemIds.Distinct().ToList();

        return await ExecuteInTransactionAsync(async (db, tx, token) =>
        {
            var channel = await GetOwnedChannelAsync(db, channelId, ownerId, includeSlots: true, token);

            var loadedVideos = await db.VideoItems
                .Where(v => distinctIds.Contains(v.Id) && (v.OwnerId == ownerId || v.OwnerId == null))
                .ToDictionaryAsync(v => v.Id, token);

            var orderedVideos = new List<VideoItem>(videoItemIds.Count);
            foreach (var videoId in videoItemIds)
            {
                if (!loadedVideos.TryGetValue(videoId, out var video))
                {
                    return (false, $"Video item '{videoId}' was not found.", 0);
                }

                if (video.DurationSeconds <= 0)
                {
                    return (false, $"Video '{video.Title}' has an invalid duration.", 0);
                }

                orderedVideos.Add(video);
            }

            var existingSlots = channel.Slots.ToList();
            var nextSortOrder = GetNextSortOrder(existingSlots);

            List<ScheduleSlot> candidateSlots;
            if (loopToFillDay)
            {
                candidateSlots = BuildFullDayLoopedSlots(
                    channelId,
                    orderedVideos,
                    startSecondOfDay,
                    daysMask,
                    nextSortOrder);
            }
            else
            {
                candidateSlots = scheduleEngine.BuildSequentialSlots(
                    channelId,
                    orderedVideos,
                    startSecondOfDay,
                    daysMask,
                    nextSortOrder).ToList();
            }

            if (candidateSlots.Count == 0)
            {
                return (false, "None of the selected videos fit within the broadcast day from that start time.", 0);
            }

            var conflictError = ApplyOverlapPolicy(db, existingSlots, candidateSlots, replaceOverlaps);
            if (conflictError is not null)
            {
                return (false, conflictError, 0);
            }

            foreach (var slot in candidateSlots)
            {
                if (slot.Id == Guid.Empty)
                {
                    slot.Id = Guid.NewGuid();
                }

                slot.ChannelId = channelId;
            }

            await db.ScheduleSlots.AddRangeAsync(candidateSlots, token);
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return (true, (string?)null, candidateSlots.Count);
        }, ct);
    }

    public async Task<(bool Success, string? Error)> AddSingleSlotAsync(
        Guid channelId,
        string ownerId,
        SingleSlotFormModel form,
        bool replaceOverlaps,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(form);

        if (form.DaysOfWeekMask == DaysOfWeekMask.None)
        {
            return (false, "Select at least one broadcast day.");
        }

        if (!TryParseStartSecondOfDay(form.StartTime, out var startSecondOfDay))
        {
            return (false, "Start time must be a valid time of day (e.g. 20:00 or 20:00:00).");
        }

        if (form.DurationSeconds < 0)
        {
            return (false, "Duration must be greater than 0 seconds.");
        }

        return await ExecuteInTransactionAsync(async (db, tx, token) =>
        {
            var channel = await GetOwnedChannelAsync(db, channelId, ownerId, includeSlots: true, token);

            var video = await db.VideoItems.FirstOrDefaultAsync(
                v => v.Id == form.VideoItemId && (v.OwnerId == ownerId || v.OwnerId == null),
                token);
            if (video is null)
            {
                return (false, "Selected video was not found.");
            }

            var effectiveDuration = form.DurationSeconds > 0 ? form.DurationSeconds : video.DurationSeconds;
            if (effectiveDuration <= 0)
            {
                return (false, "Duration must be greater than 0 seconds.");
            }

            if (effectiveDuration > SecondsPerDay)
            {
                return (false, "Duration cannot exceed 24 hours (86,400 seconds).");
            }

            var existingSlots = channel.Slots.ToList();
            var candidate = new ScheduleSlot
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                VideoItemId = video.Id,
                DaysOfWeekMask = form.DaysOfWeekMask,
                StartSecondOfDay = startSecondOfDay,
                DurationSeconds = effectiveDuration,
                CustomTitle = string.IsNullOrWhiteSpace(form.CustomTitle) ? null : form.CustomTitle.Trim(),
                SortOrder = GetNextSortOrder(existingSlots)
            };

            var conflictError = ApplyOverlapPolicy(db, existingSlots, [candidate], replaceOverlaps);
            if (conflictError is not null)
            {
                return (false, conflictError);
            }

            db.ScheduleSlots.Add(candidate);
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return (true, (string?)null);
        }, ct);
    }

    public async Task DeleteSlotAsync(Guid channelId, Guid slotId, string ownerId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await GetOwnedChannelAsync(db, channelId, ownerId, includeSlots: false, ct);

        var slot = await db.ScheduleSlots
            .FirstOrDefaultAsync(s => s.Id == slotId && s.ChannelId == channelId, ct);

        if (slot is null)
        {
            return;
        }

        db.ScheduleSlots.Remove(slot);
        await db.SaveChangesAsync(ct);
    }

    public async Task ClearChannelScheduleAsync(Guid channelId, string ownerId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await GetOwnedChannelAsync(db, channelId, ownerId, includeSlots: false, ct);

        var slots = await db.ScheduleSlots
            .Where(s => s.ChannelId == channelId)
            .ToListAsync(ct);

        if (slots.Count == 0)
        {
            return;
        }

        db.ScheduleSlots.RemoveRange(slots);
        await db.SaveChangesAsync(ct);
    }

    private List<ScheduleSlot> BuildFullDayLoopedSlots(
        Guid channelId,
        IReadOnlyList<VideoItem> orderedVideos,
        int startSecondOfDay,
        DaysOfWeekMask daysMask,
        int startingSortOrder)
    {
        var tiledVideos = new List<VideoItem>();
        var cumulativeSeconds = 0;
        var index = 0;

        while (cumulativeSeconds < SecondsPerDay)
        {
            var next = orderedVideos[index];
            if (cumulativeSeconds + next.DurationSeconds <= SecondsPerDay)
            {
                tiledVideos.Add(next);
                cumulativeSeconds += next.DurationSeconds;
                index = (index + 1) % orderedVideos.Count;
                continue;
            }

            // Try to fit a shorter eligible clip cleanly before truncating the loop boundary.
            var remaining = SecondsPerDay - cumulativeSeconds;
            var shorter = orderedVideos.FirstOrDefault(v => v.DurationSeconds <= remaining);
            if (shorter is not null)
            {
                tiledVideos.Add(shorter);
                cumulativeSeconds += shorter.DurationSeconds;
                index = (index + 1) % orderedVideos.Count;
                continue;
            }

            break;
        }

        var slots = scheduleEngine.BuildSequentialSlots(
            channelId,
            tiledVideos,
            startSecondOfDay,
            daysMask,
            startingSortOrder).ToList();

        var assignedSeconds = slots.Sum(s => s.DurationSeconds);
        var leftover = SecondsPerDay - assignedSeconds;
        if (leftover > 0 && orderedVideos.Count > 0)
        {
            var fillerVideo = orderedVideos[index % orderedVideos.Count];
            var cursor = startSecondOfDay + assignedSeconds;
            slots.Add(new ScheduleSlot
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                VideoItemId = fillerVideo.Id,
                DaysOfWeekMask = daysMask.ShiftDays(cursor / SecondsPerDay),
                StartSecondOfDay = cursor % SecondsPerDay,
                DurationSeconds = leftover,
                SortOrder = startingSortOrder + slots.Count
            });
        }

        return slots;
    }

    private async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<ApplicationDbContext, IDbContextTransaction, CancellationToken, Task<TResult>> operation,
        CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            return await operation(db, tx, ct);
        });
    }

    private static async Task<Channel> GetOwnedChannelAsync(
        ApplicationDbContext db,
        Guid channelId,
        string ownerId,
        bool includeSlots,
        CancellationToken ct)
    {
        IQueryable<Channel> query = db.Channels;
        if (includeSlots)
        {
            query = query.Include(c => c.Slots);
        }

        var channel = await query.FirstOrDefaultAsync(c => c.Id == channelId, ct)
            ?? throw new InvalidOperationException("Channel not found.");

        if (!string.Equals(channel.OwnerId, ownerId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("You do not have permission to modify this channel.");
        }

        return channel;
    }

    private static async Task EnsureChannelUniquenessAsync(
        ApplicationDbContext db,
        int channelNumber,
        string slug,
        Guid? excludeChannelId,
        CancellationToken ct)
    {
        var numberExists = await db.Channels.AnyAsync(
            c => (!excludeChannelId.HasValue || c.Id != excludeChannelId.Value) && c.ChannelNumber == channelNumber,
            ct);
        if (numberExists)
        {
            throw new InvalidOperationException($"Channel number {channelNumber} is already in use.");
        }

        var slugExists = await db.Channels.AnyAsync(
            c => (!excludeChannelId.HasValue || c.Id != excludeChannelId.Value) && c.Slug == slug,
            ct);
        if (slugExists)
        {
            throw new InvalidOperationException($"Channel slug '{slug}' is already in use.");
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return true;
        }

        return ex.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static (string Name, string Slug, string Category, string TimeZoneId) ValidateAndNormalizeChannelForm(
        ChannelFormModel form)
    {
        if (form.ChannelNumber <= 0)
        {
            throw new InvalidOperationException("Channel number must be a positive integer.");
        }

        var name = (form.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            throw new InvalidOperationException("Channel name is required.");
        }

        if (name.Length > 100)
        {
            throw new InvalidOperationException("Channel name cannot exceed 100 characters.");
        }

        var slug = NormalizeSlug(form.Slug, name);
        if (string.IsNullOrEmpty(slug))
        {
            throw new InvalidOperationException("Channel slug is required.");
        }

        var category = string.IsNullOrWhiteSpace(form.Category) ? "General" : form.Category.Trim();
        if (category.Length > 40)
        {
            throw new InvalidOperationException("Channel category cannot exceed 40 characters.");
        }

        var timeZoneId = string.IsNullOrWhiteSpace(form.TimeZoneId) ? "Asia/Manila" : form.TimeZoneId.Trim();
        if (timeZoneId.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            throw new InvalidOperationException($"Time zone '{timeZoneId}' is not valid.");
        }

        return (name, slug, category, timeZoneId);
    }

    private static string NormalizeSlug(string? rawSlug, string fallbackName)
    {
        var source = string.IsNullOrWhiteSpace(rawSlug) ? fallbackName : rawSlug;
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        var chars = new char[source.Length];
        var length = 0;
        var previousWasHyphen = false;

        foreach (var ch in source.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                chars[length++] = ch;
                previousWasHyphen = false;
            }
            else if (!previousWasHyphen && length > 0)
            {
                chars[length++] = '-';
                previousWasHyphen = true;
            }
        }

        while (length > 0 && chars[length - 1] == '-')
        {
            length--;
        }

        if (length > 80)
        {
            length = 80;
            while (length > 0 && chars[length - 1] == '-')
            {
                length--;
            }
        }

        return new string(chars, 0, length);
    }

    private static int GetNextSortOrder(IReadOnlyCollection<ScheduleSlot> existingSlots) =>
        existingSlots.Count == 0 ? 0 : existingSlots.Max(s => s.SortOrder) + 1;

    private string? ApplyOverlapPolicy(
        ApplicationDbContext db,
        IReadOnlyList<ScheduleSlot> existingSlots,
        IReadOnlyList<ScheduleSlot> candidateSlots,
        bool replaceOverlaps)
    {
        var conflicts = scheduleEngine.FindOverlaps(existingSlots, candidateSlots);
        if (conflicts.Count == 0)
        {
            return null;
        }

        var conflictIds = conflicts.Select(c => c.ExistingSlot.Id).ToHashSet();
        var conflictingSlots = existingSlots.Where(s => conflictIds.Contains(s.Id)).ToList();

        if (!replaceOverlaps)
        {
            return $"Schedule conflicts with {conflictingSlots.Count} existing slot(s). Enable replace overlaps to overwrite them.";
        }

        // Subtract only the specific scheduled start day bits that collide with candidate slots.
        foreach (var existing in conflictingSlots)
        {
            var maskToRemove = DaysOfWeekMask.None;
            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                var dayMask = day.ToMask();
                if (!existing.DaysOfWeekMask.HasFlag(dayMask))
                {
                    continue;
                }

                var singleDayProbe = new ScheduleSlot
                {
                    Id = existing.Id,
                    StartSecondOfDay = existing.StartSecondOfDay,
                    DurationSeconds = existing.DurationSeconds,
                    DaysOfWeekMask = dayMask
                };

                if (scheduleEngine.FindOverlaps([singleDayProbe], candidateSlots).Count > 0)
                {
                    maskToRemove |= dayMask;
                }
            }

            existing.DaysOfWeekMask &= ~maskToRemove;
            if (existing.DaysOfWeekMask == DaysOfWeekMask.None)
            {
                db.ScheduleSlots.Remove(existing);
            }
        }

        return null;
    }

    private static bool TryParseStartSecondOfDay(string? startTime, out int startSecondOfDay)
    {
        startSecondOfDay = 0;
        if (string.IsNullOrWhiteSpace(startTime))
        {
            return false;
        }

        var trimmed = startTime.Trim();
        if (TimeOnly.TryParseExact(trimmed, SupportedTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || TimeOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            startSecondOfDay = (int)parsed.ToTimeSpan().TotalSeconds;
            return startSecondOfDay is >= 0 and < SecondsPerDay;
        }

        return false;
    }

    private static string Clamp(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
