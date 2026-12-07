using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services.Abstractions;

namespace SchedulerTzy.Web.Services;

/// <summary>
/// Deterministic wall-clock broadcast scheduler for live TV playback, sequential packing, and overlap detection.
/// </summary>
public sealed class BroadcastScheduleEngine : IBroadcastScheduleEngine
{
    private const int SecondsPerDay = 86_400;

    public BroadcastState GetBroadcastState(
        Channel channel,
        IReadOnlyList<ScheduleSlot> slots,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(slots);

        var tz = ResolveTimeZone(channel.TimeZoneId);
        var channelLocalNow = TimeZoneInfo.ConvertTime(utcNow, tz);
        var nowSec = (int)channelLocalNow.TimeOfDay.TotalSeconds;
        var todayDate = channelLocalNow.Date;
        var today = channelLocalNow.DayOfWeek;
        var yesterday = todayDate.AddDays(-1).DayOfWeek;

        var validSlots = slots
            .Where(s => s is not null && s.DurationSeconds > 0 && s.DaysOfWeekMask != DaysOfWeekMask.None)
            .OrderBy(s => s.StartSecondOfDay)
            .ThenBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToList();

        var (nowPlaying, currentEndTotalSec) = FindNowPlaying(
            validSlots,
            todayDate,
            today,
            yesterday,
            nowSec,
            tz,
            channelLocalNow.Offset);

        var utcNowTruncated = TruncateToSecond(utcNow);
        var minUpNextTotalSec = nowPlaying is not null ? currentEndTotalSec : nowSec + 1;
        var upNext = FindUpNext(validSlots, todayDate, minUpNextTotalSec, utcNowTruncated, tz, channelLocalNow.Offset);

        return new BroadcastState(
            ChannelId: channel.Id,
            ChannelNumber: channel.ChannelNumber,
            ChannelName: channel.Name,
            ChannelSlug: channel.Slug,
            TimeZoneId: tz.Id,
            ChannelLocalNow: channelLocalNow,
            IsOnAir: nowPlaying is not null,
            NowPlaying: nowPlaying,
            UpNext: upNext);
    }

    public IReadOnlyList<ScheduleSlot> BuildSequentialSlots(
        Guid channelId,
        IReadOnlyList<VideoItem> videos,
        int startSecondOfDay,
        DaysOfWeekMask daysMask,
        int startingSortOrder = 0)
    {
        ArgumentNullException.ThrowIfNull(videos);

        var clampedStart = Math.Clamp(startSecondOfDay, 0, SecondsPerDay - 1);
        var cursor = clampedStart;
        var totalBlockSeconds = 0;
        var sortOrder = startingSortOrder;
        var result = new List<ScheduleSlot>(videos.Count);

        foreach (var video in videos)
        {
            if (video is null || video.DurationSeconds <= 0)
            {
                continue;
            }

            if (totalBlockSeconds + video.DurationSeconds > SecondsPerDay)
            {
                break;
            }

            var dayOffset = cursor / SecondsPerDay;
            result.Add(new ScheduleSlot
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                VideoItemId = video.Id,
                DaysOfWeekMask = daysMask.ShiftDays(dayOffset),
                StartSecondOfDay = cursor % SecondsPerDay,
                DurationSeconds = video.DurationSeconds,
                SortOrder = sortOrder++
            });

            cursor += video.DurationSeconds;
            totalBlockSeconds += video.DurationSeconds;
        }

        return result;
    }

    public IReadOnlyList<SlotOverlapConflict> FindOverlaps(
        IReadOnlyList<ScheduleSlot> existingSlots,
        IReadOnlyList<ScheduleSlot> candidateSlots)
    {
        ArgumentNullException.ThrowIfNull(existingSlots);
        ArgumentNullException.ThrowIfNull(candidateSlots);

        if (existingSlots.Count == 0 || candidateSlots.Count == 0)
        {
            return Array.Empty<SlotOverlapConflict>();
        }

        var expandedExisting = existingSlots
            .Where(s => s is not null && s.DurationSeconds > 0 && s.DaysOfWeekMask != DaysOfWeekMask.None)
            .Select(s => (Slot: s, IntervalsByDay: ExpandSlotIntervals(s)))
            .ToList();

        var expandedCandidates = candidateSlots
            .Where(s => s is not null && s.DurationSeconds > 0 && s.DaysOfWeekMask != DaysOfWeekMask.None)
            .Select(s => (Slot: s, IntervalsByDay: ExpandSlotIntervals(s)))
            .ToList();

        var conflicts = new List<SlotOverlapConflict>();

        foreach (var (existing, existingDays) in expandedExisting)
        {
            foreach (var (candidate, candidateDays) in expandedCandidates)
            {
                var overlappingDays = ComputeOverlappingDays(existingDays, candidateDays);
                if (overlappingDays != DaysOfWeekMask.None)
                {
                    conflicts.Add(new SlotOverlapConflict(existing, candidate, overlappingDays));
                }
            }
        }

        return conflicts;
    }

    private static (NowPlayingProgram? Program, int CurrentEndTotalSec) FindNowPlaying(
        List<ScheduleSlot> validSlots,
        DateTime todayDate,
        DayOfWeek today,
        DayOfWeek yesterday,
        int nowSec,
        TimeZoneInfo tz,
        TimeSpan currentLocalOffset)
    {
        // a) Check today's scheduled slots first.
        foreach (var slot in validSlots)
        {
            if (!slot.DaysOfWeekMask.Matches(today))
            {
                continue;
            }

            var slotEnd = slot.StartSecondOfDay + slot.DurationSeconds;
            if (nowSec >= slot.StartSecondOfDay && nowSec < slotEnd)
            {
                var seekOffset = nowSec - slot.StartSecondOfDay;
                var remaining = slotEnd - nowSec;
                var program = CreateNowPlayingProgram(slot, todayDate, seekOffset, remaining, tz, currentLocalOffset);
                return (program, slotEnd);
            }
        }

        // b) Check yesterday's slots that spill past midnight into today.
        var yesterdayDate = todayDate.AddDays(-1);
        var shiftedNowSec = nowSec + SecondsPerDay;

        foreach (var slot in validSlots)
        {
            if (!slot.DaysOfWeekMask.Matches(yesterday))
            {
                continue;
            }

            var slotEnd = slot.StartSecondOfDay + slot.DurationSeconds;
            if (slotEnd > SecondsPerDay && shiftedNowSec < slotEnd)
            {
                var seekOffset = (SecondsPerDay - slot.StartSecondOfDay) + nowSec;
                var remaining = slotEnd - shiftedNowSec;
                var program = CreateNowPlayingProgram(slot, yesterdayDate, seekOffset, remaining, tz, preferredOffset: null);
                return (program, slotEnd - SecondsPerDay);
            }
        }

        return (null, 0);
    }

    private static NowPlayingProgram CreateNowPlayingProgram(
        ScheduleSlot slot,
        DateTime startDate,
        int seekOffsetSeconds,
        int remainingSeconds,
        TimeZoneInfo tz,
        TimeSpan? preferredOffset)
    {
        var slotStartLocal = startDate.AddSeconds(slot.StartSecondOfDay);
        var slotStartUtc = ConvertLocalToUtcOffset(slotStartLocal, tz, preferredOffset);
        var slotEndUtc = slotStartUtc.AddSeconds(slot.DurationSeconds);

        return new NowPlayingProgram(
            SlotId: slot.Id,
            YouTubeVideoId: slot.VideoItem?.YouTubeVideoId ?? string.Empty,
            Title: ResolveProgramTitle(slot),
            Author: slot.VideoItem?.Author ?? string.Empty,
            ThumbnailUrl: slot.VideoItem?.ThumbnailUrl ?? string.Empty,
            StartSecondOfDay: slot.StartSecondOfDay,
            DurationSeconds: slot.DurationSeconds,
            SeekOffsetSeconds: seekOffsetSeconds,
            RemainingSeconds: remainingSeconds,
            SlotStartUtc: slotStartUtc,
            SlotEndUtc: slotEndUtc);
    }

    private static UpcomingProgram? FindUpNext(
        List<ScheduleSlot> validSlots,
        DateTime todayDate,
        int minStartTotalSec,
        DateTimeOffset utcNowTruncated,
        TimeZoneInfo tz,
        TimeSpan currentLocalOffset)
    {
        for (var dayOffset = 0; dayOffset <= 7; dayOffset++)
        {
            var targetDate = todayDate.AddDays(dayOffset);
            var targetDay = targetDate.DayOfWeek;
            var dayBaseSeconds = dayOffset * SecondsPerDay;
            TimeSpan? preferredOffset = dayOffset == 0 ? currentLocalOffset : null;

            foreach (var slot in validSlots)
            {
                if (!slot.DaysOfWeekMask.Matches(targetDay))
                {
                    continue;
                }

                var candidateTotalSec = dayBaseSeconds + slot.StartSecondOfDay;
                if (candidateTotalSec < minStartTotalSec)
                {
                    continue;
                }

                var startsAtLocal = targetDate.AddSeconds(slot.StartSecondOfDay);
                var startsAtUtc = ConvertLocalToUtcOffset(startsAtLocal, tz, preferredOffset);
                var startsInSeconds = (int)Math.Max(0, (startsAtUtc - utcNowTruncated).TotalSeconds);

                return new UpcomingProgram(
                    SlotId: slot.Id,
                    YouTubeVideoId: slot.VideoItem?.YouTubeVideoId ?? string.Empty,
                    Title: ResolveProgramTitle(slot),
                    ThumbnailUrl: slot.VideoItem?.ThumbnailUrl ?? string.Empty,
                    StartSecondOfDay: slot.StartSecondOfDay,
                    DurationSeconds: slot.DurationSeconds,
                    StartsAtUtc: startsAtUtc,
                    StartsInSeconds: startsInSeconds);
            }
        }

        return null;
    }

    private static List<DayInterval>[] ExpandSlotIntervals(ScheduleSlot slot)
    {
        var byDay = new List<DayInterval>[7];
        var normalizedStart = ((slot.StartSecondOfDay % SecondsPerDay) + SecondsPerDay) % SecondsPerDay;

        for (var dayIndex = 0; dayIndex < 7; dayIndex++)
        {
            var day = (DayOfWeek)dayIndex;
            if (!slot.DaysOfWeekMask.Matches(day))
            {
                continue;
            }

            var remaining = slot.DurationSeconds;
            var cursorStart = normalizedStart;
            var currentDayIndex = dayIndex;

            while (remaining > 0)
            {
                var segmentEnd = Math.Min(SecondsPerDay, cursorStart + remaining);
                byDay[currentDayIndex] ??= new List<DayInterval>(2);
                byDay[currentDayIndex].Add(new DayInterval(cursorStart, segmentEnd));

                remaining -= segmentEnd - cursorStart;
                cursorStart = 0;
                currentDayIndex = (currentDayIndex + 1) % 7;
            }
        }

        return byDay;
    }

    private static DaysOfWeekMask ComputeOverlappingDays(
        List<DayInterval>[] existingDays,
        List<DayInterval>[] candidateDays)
    {
        var overlappingDays = DaysOfWeekMask.None;

        for (var dayIndex = 0; dayIndex < 7; dayIndex++)
        {
            var existingList = existingDays[dayIndex];
            var candidateList = candidateDays[dayIndex];
            if (existingList is null || candidateList is null)
            {
                continue;
            }

            if (HasAnyIntervalOverlap(existingList, candidateList))
            {
                overlappingDays |= ((DayOfWeek)dayIndex).ToMask();
            }
        }

        return overlappingDays;
    }

    private static bool HasAnyIntervalOverlap(List<DayInterval> a, List<DayInterval> b)
    {
        foreach (var left in a)
        {
            foreach (var right in b)
            {
                if (left.Start < right.End && right.Start < left.End)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string ResolveProgramTitle(ScheduleSlot slot) =>
        !string.IsNullOrWhiteSpace(slot.CustomTitle)
            ? slot.CustomTitle
            : slot.VideoItem?.Title ?? "Scheduled Program";

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId) &&
            TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var tz))
        {
            return tz;
        }

        return TimeZoneInfo.Utc;
    }

    private static DateTimeOffset ConvertLocalToUtcOffset(
        DateTime localTime,
        TimeZoneInfo tz,
        TimeSpan? preferredOffset = null)
    {
        var unspecified = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        while (tz.IsInvalidTime(unspecified))
        {
            // Advance past DST spring-forward gap so wall-clock conversion never throws.
            unspecified = unspecified.AddMinutes(1);
        }

        if (preferredOffset.HasValue && tz.IsAmbiguousTime(unspecified))
        {
            var offsets = tz.GetAmbiguousTimeOffsets(unspecified);
            if (offsets.Contains(preferredOffset.Value))
            {
                return new DateTimeOffset(unspecified, preferredOffset.Value).ToUniversalTime();
            }
        }

        var utcDateTime = TimeZoneInfo.ConvertTimeToUtc(unspecified, tz);
        return new DateTimeOffset(utcDateTime, TimeSpan.Zero);
    }

    private static DateTimeOffset TruncateToSecond(DateTimeOffset value)
    {
        var utcTicks = value.UtcDateTime.Ticks;
        var truncatedTicks = utcTicks - (utcTicks % TimeSpan.TicksPerSecond);
        return new DateTimeOffset(truncatedTicks, TimeSpan.Zero);
    }

    private readonly record struct DayInterval(int Start, int End);
}
