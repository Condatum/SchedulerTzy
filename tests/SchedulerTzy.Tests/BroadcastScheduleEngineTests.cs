using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services;
using SchedulerTzy.Web.State;

namespace SchedulerTzy.Tests;

public class BroadcastScheduleEngineTests
{
    private readonly BroadcastScheduleEngine _engine = new();

    private static Channel CreateChannel(string timeZoneId = "UTC") => new()
    {
        Id = Guid.NewGuid(),
        ChannelNumber = 101,
        Name = "Retro Synth TV",
        Slug = "retro-synth",
        TimeZoneId = timeZoneId,
        IsPublic = true
    };

    private static VideoItem CreateVideo(string videoId, string title, int durationSeconds, string author = "Creator") => new()
    {
        Id = Guid.NewGuid(),
        YouTubeVideoId = videoId,
        Title = title,
        Author = author,
        ThumbnailUrl = $"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg",
        DurationSeconds = durationSeconds
    };

    private static ScheduleSlot CreateSlot(
        Guid channelId,
        VideoItem? video,
        int startSecondOfDay,
        int durationSeconds,
        DaysOfWeekMask daysMask = DaysOfWeekMask.EveryDay,
        string? customTitle = null,
        int sortOrder = 0) => new()
    {
        Id = Guid.NewGuid(),
        ChannelId = channelId,
        VideoItemId = video?.Id ?? Guid.NewGuid(),
        VideoItem = video,
        StartSecondOfDay = startSecondOfDay,
        DurationSeconds = durationSeconds,
        DaysOfWeekMask = daysMask,
        CustomTitle = customTitle,
        SortOrder = sortOrder
    };

    [Fact]
    public void GetBroadcastState_AtExactBoundarySecondZero_IsOnAirWithZeroSeek()
    {
        var channel = CreateChannel("UTC");
        var video = CreateVideo("vid001", "Morning Show", 1800);
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 36_000, durationSeconds: 1800); // 10:00:00 - 10:30:00
        var utcNow = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero); // Monday

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.True(state.IsOnAir);
        Assert.NotNull(state.NowPlaying);
        Assert.Equal(slot.Id, state.NowPlaying.SlotId);
        Assert.Equal("Morning Show", state.NowPlaying.Title);
        Assert.Equal(0, state.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(1800, state.NowPlaying.RemainingSeconds);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero), state.NowPlaying.SlotStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 10, 30, 0, TimeSpan.Zero), state.NowPlaying.SlotEndUtc);
    }

    [Fact]
    public void GetBroadcastState_AtFinalSecondOfSlot_HasOneSecondRemaining()
    {
        var channel = CreateChannel("UTC");
        var video = CreateVideo("vid002", "News Flash", 600);
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 36_000, durationSeconds: 600); // 10:00:00 - 10:10:00
        var utcNow = new DateTimeOffset(2026, 6, 1, 10, 9, 59, TimeSpan.Zero);

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.True(state.IsOnAir);
        Assert.NotNull(state.NowPlaying);
        Assert.Equal(599, state.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(1, state.NowPlaying.RemainingSeconds);
    }

    [Fact]
    public void GetBroadcastState_AtExactEndSecond_IsOffAir()
    {
        var channel = CreateChannel("UTC");
        var video = CreateVideo("vid003", "Midday Clip", 600);
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 36_000, durationSeconds: 600, daysMask: DaysOfWeekMask.Monday);
        var utcNow = new DateTimeOffset(2026, 6, 1, 10, 10, 0, TimeSpan.Zero); // Monday 10:10:00

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.False(state.IsOnAir);
        Assert.Null(state.NowPlaying);
        Assert.NotNull(state.UpNext);
        Assert.Equal(new DateTimeOffset(2026, 6, 8, 10, 0, 0, TimeSpan.Zero), state.UpNext.StartsAtUtc);
    }

    [Fact]
    public void GetBroadcastState_CrossMidnightSpillover_PlaysThroughMidnightAndEndsCleanly()
    {
        var channel = CreateChannel("UTC");
        var lateShow = CreateVideo("late01", "Midnight Cinema", 3600); // 1 hour
        // Monday 23:30:00 (84600) -> Tuesday 00:30:00 (1800)
        var lateSlot = CreateSlot(channel.Id, lateShow, startSecondOfDay: 84_600, durationSeconds: 3600, daysMask: DaysOfWeekMask.Monday);

        // Monday 23:45:00
        var mondayNight = _engine.GetBroadcastState(channel, [lateSlot], new DateTimeOffset(2026, 6, 1, 23, 45, 0, TimeSpan.Zero));
        Assert.True(mondayNight.IsOnAir);
        Assert.NotNull(mondayNight.NowPlaying);
        Assert.Equal(900, mondayNight.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(2700, mondayNight.NowPlaying.RemainingSeconds);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 23, 30, 0, TimeSpan.Zero), mondayNight.NowPlaying.SlotStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 6, 2, 0, 30, 0, TimeSpan.Zero), mondayNight.NowPlaying.SlotEndUtc);

        // Tuesday 00:00:00 (midnight boundary)
        var tuesdayMidnight = _engine.GetBroadcastState(channel, [lateSlot], new DateTimeOffset(2026, 6, 2, 0, 0, 0, TimeSpan.Zero));
        Assert.True(tuesdayMidnight.IsOnAir);
        Assert.NotNull(tuesdayMidnight.NowPlaying);
        Assert.Equal(1800, tuesdayMidnight.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(1800, tuesdayMidnight.NowPlaying.RemainingSeconds);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 23, 30, 0, TimeSpan.Zero), tuesdayMidnight.NowPlaying.SlotStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 6, 2, 0, 30, 0, TimeSpan.Zero), tuesdayMidnight.NowPlaying.SlotEndUtc);

        // Tuesday 00:29:59 (final second of spillover)
        var tuesdayFinalSec = _engine.GetBroadcastState(channel, [lateSlot], new DateTimeOffset(2026, 6, 2, 0, 29, 59, TimeSpan.Zero));
        Assert.True(tuesdayFinalSec.IsOnAir);
        Assert.NotNull(tuesdayFinalSec.NowPlaying);
        Assert.Equal(3599, tuesdayFinalSec.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(1, tuesdayFinalSec.NowPlaying.RemainingSeconds);

        // Tuesday 00:30:00 (spillover finished)
        var tuesdayEnded = _engine.GetBroadcastState(channel, [lateSlot], new DateTimeOffset(2026, 6, 2, 0, 30, 0, TimeSpan.Zero));
        Assert.False(tuesdayEnded.IsOnAir);
        Assert.Null(tuesdayEnded.NowPlaying);
    }

    [Fact]
    public void GetBroadcastState_ConvertsUtcToChannelTimeZoneForDayMatchingAndUtcBounds()
    {
        // Asia/Manila is UTC+8. Sunday 2026-05-31 18:00:00 UTC is Monday 2026-06-01 02:00:00 +08:00.
        var channel = CreateChannel("Asia/Manila");
        var video = CreateVideo("mnl01", "Manila Dawn", 1800);
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 7_200, durationSeconds: 1800, daysMask: DaysOfWeekMask.Monday);
        var utcNow = new DateTimeOffset(2026, 5, 31, 18, 10, 0, TimeSpan.Zero);

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.Equal("Asia/Manila", state.TimeZoneId);
        Assert.Equal(TimeSpan.FromHours(8), state.ChannelLocalNow.Offset);
        Assert.Equal(DayOfWeek.Monday, state.ChannelLocalNow.DayOfWeek);
        Assert.True(state.IsOnAir);
        Assert.NotNull(state.NowPlaying);
        Assert.Equal(600, state.NowPlaying.SeekOffsetSeconds);
        Assert.Equal(1200, state.NowPlaying.RemainingSeconds);
        Assert.Equal(new DateTimeOffset(2026, 5, 31, 18, 0, 0, TimeSpan.Zero), state.NowPlaying.SlotStartUtc);
        Assert.Equal(new DateTimeOffset(2026, 5, 31, 18, 30, 0, TimeSpan.Zero), state.NowPlaying.SlotEndUtc);
    }

    [Fact]
    public void GetBroadcastState_InvalidTimeZone_FallsBackToUtc()
    {
        var channel = CreateChannel("Invalid/Mars_Olympus");
        var video = CreateVideo("utc01", "Fallback Program", 300);
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 3600, durationSeconds: 300);
        var utcNow = new DateTimeOffset(2026, 6, 1, 1, 1, 0, TimeSpan.Zero);

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.Equal("UTC", state.TimeZoneId);
        Assert.Equal(TimeSpan.Zero, state.ChannelLocalNow.Offset);
        Assert.True(state.IsOnAir);
        Assert.Equal(60, state.NowPlaying!.SeekOffsetSeconds);
    }

    [Fact]
    public void GetBroadcastState_TitleResolution_PrefersCustomTitleThenVideoTitleThenDefault()
    {
        var channel = CreateChannel("UTC");
        var video = CreateVideo("vidA", "Original Video Title", 600);
        var customSlot = CreateSlot(channel.Id, video, 0, 600, customTitle: "Custom Block");
        var videoSlot = CreateSlot(channel.Id, video, 600, 600, customTitle: "   ");
        var orphanSlot = CreateSlot(channel.Id, null, 1200, 600, customTitle: null);

        var state1 = _engine.GetBroadcastState(channel, [customSlot, videoSlot, orphanSlot], new DateTimeOffset(2026, 6, 1, 0, 1, 0, TimeSpan.Zero));
        var state2 = _engine.GetBroadcastState(channel, [customSlot, videoSlot, orphanSlot], new DateTimeOffset(2026, 6, 1, 0, 11, 0, TimeSpan.Zero));
        var state3 = _engine.GetBroadcastState(channel, [customSlot, videoSlot, orphanSlot], new DateTimeOffset(2026, 6, 1, 0, 21, 0, TimeSpan.Zero));

        Assert.Equal("Custom Block", state1.NowPlaying!.Title);
        Assert.Equal("Original Video Title", state2.NowPlaying!.Title);
        Assert.Equal("Scheduled Program", state3.NowPlaying!.Title);
    }

    [Fact]
    public void GetBroadcastState_UpNext_PicksBackToBackSlotAndAcrossMultiDayGaps()
    {
        var channel = CreateChannel("UTC");
        var first = CreateVideo("v1", "First", 600);
        var second = CreateVideo("v2", "Second", 600);
        var friday = CreateVideo("v3", "Friday Special", 1200);

        var slot1 = CreateSlot(channel.Id, first, startSecondOfDay: 64_800, durationSeconds: 600, daysMask: DaysOfWeekMask.Monday); // Mon 18:00-18:10
        var slot2 = CreateSlot(channel.Id, second, startSecondOfDay: 65_400, durationSeconds: 600, daysMask: DaysOfWeekMask.Monday); // Mon 18:10-18:20
        var slot3 = CreateSlot(channel.Id, friday, startSecondOfDay: 36_000, durationSeconds: 1200, daysMask: DaysOfWeekMask.Friday); // Fri 10:00

        // During slot1 on Monday 18:04:00 -> UpNext should be slot2 starting in 360s
        var duringSlot1 = _engine.GetBroadcastState(channel, [slot1, slot2, slot3], new DateTimeOffset(2026, 6, 1, 18, 4, 0, TimeSpan.Zero));
        Assert.True(duringSlot1.IsOnAir);
        Assert.NotNull(duringSlot1.UpNext);
        Assert.Equal(slot2.Id, duringSlot1.UpNext.SlotId);
        Assert.Equal(360, duringSlot1.UpNext.StartsInSeconds);
        Assert.Equal(duringSlot1.NowPlaying!.RemainingSeconds, duringSlot1.UpNext.StartsInSeconds);

        // Off-air on Monday 20:00:00 -> UpNext should be Friday 10:00:00 (3 days + 14 hours = 309,600s)
        var mondayNightOffAir = _engine.GetBroadcastState(channel, [slot1, slot2, slot3], new DateTimeOffset(2026, 6, 1, 20, 0, 0, TimeSpan.Zero));
        Assert.False(mondayNightOffAir.IsOnAir);
        Assert.NotNull(mondayNightOffAir.UpNext);
        Assert.Equal(slot3.Id, mondayNightOffAir.UpNext.SlotId);
        Assert.Equal(new DateTimeOffset(2026, 6, 5, 10, 0, 0, TimeSpan.Zero), mondayNightOffAir.UpNext.StartsAtUtc);
        Assert.Equal(309_600, mondayNightOffAir.UpNext.StartsInSeconds);
    }

    [Fact]
    public void GetBroadcastState_UpNext_DuringCrossMidnightSpillover_FindsSlotStartingAtSpilloverEnd()
    {
        var channel = CreateChannel("UTC");
        var late = CreateVideo("late", "Late Night", 3600);
        var early = CreateVideo("early", "Early Bird", 1800);

        var lateSlot = CreateSlot(channel.Id, late, 84_600, 3600, DaysOfWeekMask.Monday); // Mon 23:30 - Tue 00:30
        var earlySlot = CreateSlot(channel.Id, early, 1_800, 1800, DaysOfWeekMask.Tuesday); // Tue 00:30 - 01:00

        var state = _engine.GetBroadcastState(channel, [lateSlot, earlySlot], new DateTimeOffset(2026, 6, 2, 0, 15, 0, TimeSpan.Zero));

        Assert.True(state.IsOnAir);
        Assert.Equal(lateSlot.Id, state.NowPlaying!.SlotId);
        Assert.NotNull(state.UpNext);
        Assert.Equal(earlySlot.Id, state.UpNext.SlotId);
        Assert.Equal(900, state.UpNext.StartsInSeconds);
    }

    [Fact]
    public void GetBroadcastState_UpNext_WrapsSevenDaysToNextWeekSameDay()
    {
        var channel = CreateChannel("UTC");
        var mondayVideo = CreateVideo("mon", "Weekly Monday", 1800);
        var slot = CreateSlot(channel.Id, mondayVideo, startSecondOfDay: 36_000, durationSeconds: 1800, daysMask: DaysOfWeekMask.Monday);

        // Monday 2026-06-01 23:00:00 UTC -> next occurrence is Monday 2026-06-08 10:00:00 UTC (7 days - 13h = 558,000s)
        var state = _engine.GetBroadcastState(channel, [slot], new DateTimeOffset(2026, 6, 1, 23, 0, 0, TimeSpan.Zero));

        Assert.False(state.IsOnAir);
        Assert.NotNull(state.UpNext);
        Assert.Equal(slot.Id, state.UpNext.SlotId);
        Assert.Equal(new DateTimeOffset(2026, 6, 8, 10, 0, 0, TimeSpan.Zero), state.UpNext.StartsAtUtc);
        Assert.Equal(558_000, state.UpNext.StartsInSeconds);
    }

    [Fact]
    public void GetBroadcastState_DstSpringForward_ComputesExactElapsedStartsInSeconds()
    {
        // America/New_York springs forward on 2026-03-08 at 02:00 EST -> 03:00 EDT.
        var channel = CreateChannel("America/New_York");
        var slot = CreateSlot(
            channel.Id,
            CreateVideo("dst", "After Spring Forward", 1800),
            startSecondOfDay: 12_600, // 03:30 local
            durationSeconds: 1800,
            daysMask: DaysOfWeekMask.Sunday);

        // 2026-03-08 01:30:00 EST == 06:30:00 UTC
        var utcNow = new DateTimeOffset(2026, 3, 8, 6, 30, 0, TimeSpan.Zero);
        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.False(state.IsOnAir);
        Assert.NotNull(state.UpNext);
        // 01:30 EST -> 03:30 EDT is 1 real elapsed hour (3600s), not 7200s!
        Assert.Equal(3600, state.UpNext.StartsInSeconds);
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), state.UpNext.StartsAtUtc);
    }

    [Fact]
    public void GetBroadcastState_EmptyOrZeroDurationSlots_ReturnsOffAirWithNullUpNext()
    {
        var channel = CreateChannel("UTC");
        var zeroSlot = CreateSlot(channel.Id, CreateVideo("z", "Zero", 0), 36_000, 0);
        var unscheduledSlot = CreateSlot(channel.Id, CreateVideo("u", "Unscheduled", 600), 36_000, 600, DaysOfWeekMask.None);

        var state = _engine.GetBroadcastState(channel, [zeroSlot, unscheduledSlot], new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));

        Assert.False(state.IsOnAir);
        Assert.Null(state.NowPlaying);
        Assert.Null(state.UpNext);
    }

    [Fact]
    public void BuildSequentialSlots_PacksBackToBackSkipsInvalidAndRespects24HourCap()
    {
        var channelId = Guid.NewGuid();
        var v1 = CreateVideo("v1", "Part 1", 40_000);
        var vZero = CreateVideo("v0", "Broken", 0);
        var vNeg = CreateVideo("vn", "Negative", -120);
        var v2 = CreateVideo("v2", "Part 2", 46_400); // 40000 + 46400 == 86400 (exact 24h cap!)
        var v3 = CreateVideo("v3", "Overflow", 10); // Would exceed 86400 -> must stop

        var slots = _engine.BuildSequentialSlots(
            channelId,
            [v1, vZero, vNeg, v2, v3],
            startSecondOfDay: 3_600,
            daysMask: DaysOfWeekMask.Weekdays,
            startingSortOrder: 5);

        Assert.Equal(2, slots.Count);

        Assert.Equal(channelId, slots[0].ChannelId);
        Assert.Equal(v1.Id, slots[0].VideoItemId);
        Assert.Equal(3_600, slots[0].StartSecondOfDay);
        Assert.Equal(40_000, slots[0].DurationSeconds);
        Assert.Equal(DaysOfWeekMask.Weekdays, slots[0].DaysOfWeekMask);
        Assert.Equal(5, slots[0].SortOrder);

        Assert.Equal(v2.Id, slots[1].VideoItemId);
        Assert.Equal(43_600, slots[1].StartSecondOfDay);
        Assert.Equal(46_400, slots[1].DurationSeconds);
        Assert.Equal(6, slots[1].SortOrder);
    }

    [Fact]
    public void BuildSequentialSlots_ClampsStartSecondAndWrapsAcrossMidnight()
    {
        var channelId = Guid.NewGuid();
        var v1 = CreateVideo("v1", "Late Intro", 5_400); // 1.5h
        var v2 = CreateVideo("v2", "After Midnight", 1_800); // 0.5h

        var clampedNeg = _engine.BuildSequentialSlots(channelId, [v1], -500, DaysOfWeekMask.EveryDay);
        Assert.Equal(0, clampedNeg[0].StartSecondOfDay);

        var clampedHigh = _engine.BuildSequentialSlots(channelId, [v1], 99_999, DaysOfWeekMask.EveryDay);
        Assert.Equal(86_399, clampedHigh[0].StartSecondOfDay);

        // Start at 23:00:00 (82800): v1 is 82800 (ends 00:30), v2 wraps to 1800 (00:30:00)
        var wrapped = _engine.BuildSequentialSlots(channelId, [v1, v2], 82_800, DaysOfWeekMask.EveryDay);
        Assert.Equal(2, wrapped.Count);
        Assert.Equal(82_800, wrapped[0].StartSecondOfDay);
        Assert.Equal(1_800, wrapped[1].StartSecondOfDay);
    }

    [Fact]
    public void BuildSequentialSlots_PostMidnightSpillover_RotatesDaysOfWeekMask()
    {
        var channelId = Guid.NewGuid();
        var v1 = CreateVideo("v1", "Late Monday", 3_600);
        var v2 = CreateVideo("v2", "Early Tuesday", 1_800);

        // Monday 23:30 (84600): v1 spans Mon 23:30..Tue 00:30, v2 starts Tue 00:30 (1800).
        var mondaySpill = _engine.BuildSequentialSlots(channelId, [v1, v2], 84_600, DaysOfWeekMask.Monday);
        Assert.Equal(2, mondaySpill.Count);
        Assert.Equal(DaysOfWeekMask.Monday, mondaySpill[0].DaysOfWeekMask);
        Assert.Equal(84_600, mondaySpill[0].StartSecondOfDay);
        Assert.Equal(DaysOfWeekMask.Tuesday, mondaySpill[1].DaysOfWeekMask);
        Assert.Equal(1_800, mondaySpill[1].StartSecondOfDay);

        // Sunday 23:30 wraps post-midnight slots to Monday.
        var sundaySpill = _engine.BuildSequentialSlots(channelId, [v1, v2], 84_600, DaysOfWeekMask.Sunday);
        Assert.Equal(DaysOfWeekMask.Sunday, sundaySpill[0].DaysOfWeekMask);
        Assert.Equal(DaysOfWeekMask.Monday, sundaySpill[1].DaysOfWeekMask);
    }

    [Fact]
    public void FindOverlaps_TouchingBoundaryAndDisjointDays_ReturnNoConflicts()
    {
        var channelId = Guid.NewGuid();
        var existing = CreateSlot(channelId, null, startSecondOfDay: 36_000, durationSeconds: 600, daysMask: DaysOfWeekMask.Weekdays);
        var touching = CreateSlot(channelId, null, startSecondOfDay: 36_600, durationSeconds: 600, daysMask: DaysOfWeekMask.Weekdays);
        var weekendSameTime = CreateSlot(channelId, null, startSecondOfDay: 36_000, durationSeconds: 600, daysMask: DaysOfWeekMask.Weekends);

        var conflicts = _engine.FindOverlaps([existing], [touching, weekendSameTime]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void FindOverlaps_SameDayPartialIntersection_ReturnsBitmaskOfOverlappingDays()
    {
        var channelId = Guid.NewGuid();
        var existing = CreateSlot(channelId, null, startSecondOfDay: 79_200, durationSeconds: 3600, daysMask: DaysOfWeekMask.EveryDay);
        var candidate = CreateSlot(channelId, null, startSecondOfDay: 81_000, durationSeconds: 1800, daysMask: DaysOfWeekMask.Weekdays);

        var conflicts = _engine.FindOverlaps([existing], [candidate]);

        var conflict = Assert.Single(conflicts);
        Assert.Same(existing, conflict.ExistingSlot);
        Assert.Same(candidate, conflict.CandidateSlot);
        Assert.Equal(DaysOfWeekMask.Weekdays, conflict.OverlappingDays);
    }

    [Fact]
    public void FindOverlaps_CrossMidnightSpillover_DetectsSpilloverAndSaturdayToSundayWrap()
    {
        var channelId = Guid.NewGuid();

        // Monday 23:00 for 2h -> spills to Tuesday 00:00..01:00
        var monLate = CreateSlot(channelId, null, startSecondOfDay: 82_800, durationSeconds: 7200, daysMask: DaysOfWeekMask.Monday);
        var tueEarly = CreateSlot(channelId, null, startSecondOfDay: 1_800, durationSeconds: 1800, daysMask: DaysOfWeekMask.Tuesday);

        // Saturday 23:30 for 1h -> spills to Sunday 00:00..00:30
        var satLate = CreateSlot(channelId, null, startSecondOfDay: 84_600, durationSeconds: 3600, daysMask: DaysOfWeekMask.Saturday);
        var sunEarly = CreateSlot(channelId, null, startSecondOfDay: 900, durationSeconds: 1800, daysMask: DaysOfWeekMask.Sunday);

        var conflicts = _engine.FindOverlaps([monLate, satLate], [tueEarly, sunEarly]);

        Assert.Equal(2, conflicts.Count);
        Assert.Contains(conflicts, c => c.ExistingSlot == monLate && c.CandidateSlot == tueEarly && c.OverlappingDays == DaysOfWeekMask.Tuesday);
        Assert.Contains(conflicts, c => c.ExistingSlot == satLate && c.CandidateSlot == sunEarly && c.OverlappingDays == DaysOfWeekMask.Sunday);
    }

    [Fact]
    public void FindOverlaps_BothSlotsCrossMidnightOnSameDay_AggregatesMultipleOverlappingDaysInOneConflict()
    {
        var channelId = Guid.NewGuid();
        var existing = CreateSlot(channelId, null, startSecondOfDay: 82_800, durationSeconds: 7200, daysMask: DaysOfWeekMask.Monday);
        var candidate = CreateSlot(channelId, null, startSecondOfDay: 84_600, durationSeconds: 7200, daysMask: DaysOfWeekMask.Monday);

        var conflicts = _engine.FindOverlaps([existing], [candidate]);

        var conflict = Assert.Single(conflicts);
        Assert.Equal(DaysOfWeekMask.Monday | DaysOfWeekMask.Tuesday, conflict.OverlappingDays);
    }

    [Fact]
    public void TunerStateContainer_TracksStateClampsVolumeAndNotifiesOnChange()
    {
        var tuner = new TunerStateContainer();
        var notifications = 0;
        tuner.OnChange += () => notifications++;

        Assert.True(tuner.IsMuted);
        Assert.Equal(80, tuner.Volume);
        Assert.Null(tuner.CurrentChannelSlug);
        Assert.False(tuner.IsGuideVisible);

        tuner.SetMuted(true); // no-op
        Assert.Equal(0, notifications);

        tuner.SetMuted(false);
        Assert.False(tuner.IsMuted);
        Assert.Equal(1, notifications);

        tuner.SetVolume(150);
        Assert.Equal(100, tuner.Volume);
        Assert.Equal(2, notifications);

        tuner.SetVolume(-10);
        Assert.Equal(0, tuner.Volume);
        Assert.Equal(3, notifications);

        tuner.SetChannelSlug("  retro-synth  ");
        Assert.Equal("retro-synth", tuner.CurrentChannelSlug);
        Assert.Equal(4, notifications);

        tuner.SetChannelSlug("retro-synth"); // no-op after trim
        Assert.Equal(4, notifications);

        tuner.ToggleGuide();
        Assert.True(tuner.IsGuideVisible);
        Assert.Equal(5, notifications);

        tuner.SetGuideVisible(false);
        Assert.False(tuner.IsGuideVisible);
        Assert.Equal(6, notifications);
    }

    [Fact]
    public void GetBroadcastState_DstSpringForward_PreservesExactSlotDurationInUtc()
    {
        var channel = CreateChannel(timeZoneId: "America/New_York");
        var video = CreateVideo("dst_sf", "Spring Forward Show", 3600);
        // 01:30 local on 2026-03-08 (US spring-forward day, 02:00 jumps to 03:00).
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 5_400, durationSeconds: 3600, daysMask: DaysOfWeekMask.Sunday);
        // 01:45 EST = 06:45 UTC
        var utcNow = new DateTimeOffset(2026, 3, 8, 6, 45, 0, TimeSpan.Zero);

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.True(state.IsOnAir);
        Assert.NotNull(state.NowPlaying);
        Assert.Equal(TimeSpan.FromSeconds(3600), state.NowPlaying.SlotEndUtc - state.NowPlaying.SlotStartUtc);
    }

    [Fact]
    public void GetBroadcastState_DstFallBackAmbiguousHour_DisambiguatesUpNextUsingCurrentOffset()
    {
        var channel = CreateChannel(timeZoneId: "America/New_York");
        var video = CreateVideo("dst_fb", "Fall Back Show", 600);
        // 01:30 local on 2026-11-01 (US fall-back day, 01:00-02:00 occurs twice: EDT -04:00 then EST -05:00).
        var slot = CreateSlot(channel.Id, video, startSecondOfDay: 5_400, durationSeconds: 600, daysMask: DaysOfWeekMask.Sunday);
        // 01:15 EDT (first occurrence) = 05:15 UTC; 01:30 EDT should be 15 minutes (900s) away, not 75 minutes (4500s).
        var utcNow = new DateTimeOffset(2026, 11, 1, 5, 15, 0, TimeSpan.Zero);

        var state = _engine.GetBroadcastState(channel, [slot], utcNow);

        Assert.False(state.IsOnAir);
        Assert.NotNull(state.UpNext);
        Assert.Equal(900, state.UpNext.StartsInSeconds);
    }
}
