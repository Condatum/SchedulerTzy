using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SchedulerTzy.Web.Data;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services;
using SchedulerTzy.Web.Services.Abstractions;

namespace SchedulerTzy.Tests;

public sealed class ChannelStudioServiceTests : IAsyncLifetime
{
    private const string OwnerOneId = "user-owner-1";
    private const string OwnerTwoId = "user-owner-2";

    private SqliteConnection _connection = null!;
    private TestDbContextFactory _dbFactory = null!;
    private ChannelStudioService _sut = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbFactory = new TestDbContextFactory(options);

        await using var db = await _dbFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        db.Users.AddRange(
            new ApplicationUser
            {
                Id = OwnerOneId,
                UserName = "creator1",
                NormalizedUserName = "CREATOR1",
                Email = "creator1@example.com",
                NormalizedEmail = "CREATOR1@EXAMPLE.COM",
                DisplayName = "Creator One"
            },
            new ApplicationUser
            {
                Id = OwnerTwoId,
                UserName = "creator2",
                NormalizedUserName = "CREATOR2",
                Email = "creator2@example.com",
                NormalizedEmail = "CREATOR2@EXAMPLE.COM",
                DisplayName = "Creator Two"
            });

        await db.SaveChangesAsync();

        _sut = new ChannelStudioService(_dbFactory, new StubScheduleEngine());
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task CreateChannelAsync_ValidInput_PersistsChannelWithNormalizedSlug()
    {
        var created = await _sut.CreateChannelAsync(OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = 103,
            Name = "  My Retro TV!  ",
            Slug = "",
            Description = "Classic tech videos",
            Category = "Science",
            TimeZoneId = "Asia/Manila",
            IsPublic = true
        });

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal("my-retro-tv", created.Slug);
        Assert.Equal("My Retro TV!", created.Name);
        Assert.Equal(OwnerOneId, created.OwnerId);

        var publicChannels = await _sut.GetPublicChannelsAsync();
        Assert.Single(publicChannels);
        Assert.Equal(created.Id, publicChannels[0].Id);

        var ownedChannels = await _sut.GetOwnedChannelsAsync(OwnerOneId);
        Assert.Single(ownedChannels);
        Assert.Empty(await _sut.GetOwnedChannelsAsync(OwnerTwoId));
    }

    [Fact]
    public async Task CreateChannelAsync_DuplicateChannelNumber_ThrowsInvalidOperationException()
    {
        await _sut.CreateChannelAsync(OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = 103,
            Name = "Channel Alpha",
            Slug = "channel-alpha"
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sut.CreateChannelAsync(OwnerTwoId, new ChannelFormModel
            {
                ChannelNumber = 103,
                Name = "Channel Beta",
                Slug = "channel-beta"
            }));

        Assert.Contains("103", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateChannelAsync_DuplicateSlug_ThrowsInvalidOperationException()
    {
        await _sut.CreateChannelAsync(OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = 103,
            Name = "Retro TV",
            Slug = "retro-tv"
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sut.CreateChannelAsync(OwnerTwoId, new ChannelFormModel
            {
                ChannelNumber = 104,
                Name = "Retro TV Two",
                Slug = "Retro TV"
            }));

        Assert.Contains("retro-tv", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateChannelAsync_EnforcesOwnership_AndAllowsRetainingOwnNumberAndSlug()
    {
        var channel = await _sut.CreateChannelAsync(OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = 105,
            Name = "Cinema Hub",
            Slug = "cinema-hub",
            IsPublic = true
        });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.UpdateChannelAsync(channel.Id, OwnerTwoId, new ChannelFormModel
            {
                ChannelNumber = 105,
                Name = "Hijacked",
                Slug = "cinema-hub"
            }));

        Assert.Null(await _sut.GetChannelForEditorAsync(channel.Id, OwnerTwoId));
        Assert.NotNull(await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId));

        var updated = await _sut.UpdateChannelAsync(channel.Id, OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = 105,
            Name = "Cinema Hub HD",
            Slug = "cinema-hub",
            Description = "Updated",
            Category = "Movies",
            TimeZoneId = "UTC",
            IsPublic = false
        });

        Assert.Equal("Cinema Hub HD", updated.Name);
        Assert.Equal("UTC", updated.TimeZoneId);
        Assert.False(updated.IsPublic);
        Assert.Empty(await _sut.GetPublicChannelsAsync());
    }

    [Fact]
    public async Task UpsertImportedVideosAsync_InsertsAndUpdatesWithoutDuplicates()
    {
        var firstImport = await _sut.UpsertImportedVideosAsync(
            [
                new ImportedVideoDto("yt_001", "First Title", "Author A", "https://img/1.jpg", 300),
                new ImportedVideoDto("yt_002", "Second Title", "Author B", "https://img/2.jpg", 600),
                new ImportedVideoDto("yt_001", "First Title Duplicate", "Author A", "https://img/1.jpg", 300)
            ],
            "PL123");

        Assert.Equal(2, firstImport.Count);
        var originalId = firstImport[0].Id;

        var secondImport = await _sut.UpsertImportedVideosAsync(
            [
                new ImportedVideoDto("yt_001", "First Title Updated", "Author A2", "https://img/1b.jpg", 320),
                new ImportedVideoDto("yt_003", "Third Title", "Author C", "https://img/3.jpg", 450)
            ],
            "PL999");

        Assert.Equal(2, secondImport.Count);
        Assert.Equal(originalId, secondImport[0].Id);
        Assert.Equal("First Title Updated", secondImport[0].Title);
        Assert.Equal(320, secondImport[0].DurationSeconds);
        Assert.Equal("PL999", secondImport[0].SourcePlaylistId);

        await using var db = await _dbFactory.CreateDbContextAsync();
        Assert.Equal(3, await db.VideoItems.CountAsync());
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_PreservesInputOrder_AndLoadsScheduleBySlug()
    {
        var channel = await CreateChannelAsync(106, "ordered-channel");
        var videos = await SeedVideosAsync(
            ("vid_a", "Alpha", 300),
            ("vid_b", "Beta", 600));

        var videoA = videos[0];
        var videoB = videos[1];

        var result = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videoB.Id, videoA.Id, videoB.Id],
            startSecondOfDay: 36_000,
            daysMask: DaysOfWeekMask.Weekdays,
            replaceOverlaps: false);

        Assert.True(result.Success);
        Assert.Null(result.Error);
        Assert.Equal(3, result.ScheduledCount);

        var loaded = await _sut.GetChannelWithScheduleBySlugAsync("ordered-channel");
        Assert.NotNull(loaded);
        var slots = loaded.Slots.OrderBy(s => s.StartSecondOfDay).ToList();
        Assert.Equal(3, slots.Count);

        Assert.Equal(videoB.Id, slots[0].VideoItemId);
        Assert.Equal(36_000, slots[0].StartSecondOfDay);
        Assert.Equal(600, slots[0].DurationSeconds);
        Assert.Equal("Beta", slots[0].VideoItem?.Title);

        Assert.Equal(videoA.Id, slots[1].VideoItemId);
        Assert.Equal(36_600, slots[1].StartSecondOfDay);
        Assert.Equal(300, slots[1].DurationSeconds);

        Assert.Equal(videoB.Id, slots[2].VideoItemId);
        Assert.Equal(36_900, slots[2].StartSecondOfDay);
        Assert.Equal(600, slots[2].DurationSeconds);
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_WhenConflictAndReplaceFalse_RejectsWithoutModifyingSchedule()
    {
        var channel = await CreateChannelAsync(107, "conflict-reject");
        var videos = await SeedVideosAsync(
            ("vid_1", "Original", 600),
            ("vid_2", "Conflicting", 600));

        var initial = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[0].Id],
            startSecondOfDay: 36_000,
            daysMask: DaysOfWeekMask.Weekdays,
            replaceOverlaps: false);
        Assert.True(initial.Success);

        var rejected = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[1].Id],
            startSecondOfDay: 36_300,
            daysMask: DaysOfWeekMask.EveryDay,
            replaceOverlaps: false);

        Assert.False(rejected.Success);
        Assert.Equal(0, rejected.ScheduledCount);
        Assert.NotNull(rejected.Error);
        Assert.Contains("conflicts with 1 existing slot", rejected.Error, StringComparison.OrdinalIgnoreCase);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        var slot = Assert.Single(loaded.Slots);
        Assert.Equal(videos[0].Id, slot.VideoItemId);
        Assert.Equal(36_000, slot.StartSecondOfDay);
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_WhenConflictAndReplaceTrue_ReplacesOnlyConflictingSlots()
    {
        var channel = await CreateChannelAsync(108, "conflict-replace");
        var videos = await SeedVideosAsync(
            ("vid_early", "Early Morning", 600),
            ("vid_mid_1", "Mid One", 600),
            ("vid_mid_2", "Mid Two", 600),
            ("vid_wknd", "Weekend Show", 600),
            ("vid_new", "Replacement Show", 900));

        // 00:00-00:10 Weekdays (non-conflicting)
        await _sut.SchedulePlaylistBlockAsync(channel.Id, OwnerOneId, [videos[0].Id], 0, DaysOfWeekMask.Weekdays, false);
        // 10:00-10:20 Weekdays (2 slots that will conflict with 10:03:20..10:18:20)
        await _sut.SchedulePlaylistBlockAsync(channel.Id, OwnerOneId, [videos[1].Id, videos[2].Id], 36_000, DaysOfWeekMask.Weekdays, false);
        // 10:00-10:10 Weekends (same time, different days — must remain untouched)
        await _sut.SchedulePlaylistBlockAsync(channel.Id, OwnerOneId, [videos[3].Id], 36_000, DaysOfWeekMask.Weekends, false);

        var replaced = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[4].Id],
            startSecondOfDay: 36_200,
            daysMask: DaysOfWeekMask.Weekdays,
            replaceOverlaps: true);

        Assert.True(replaced.Success);
        Assert.Null(replaced.Error);
        Assert.Equal(1, replaced.ScheduledCount);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        Assert.Equal(3, loaded.Slots.Count);

        var ordered = loaded.Slots.OrderBy(s => s.StartSecondOfDay).ThenBy(s => s.DaysOfWeekMask).ToList();
        Assert.Equal(videos[0].Id, ordered[0].VideoItemId);
        Assert.Equal(videos[3].Id, ordered[1].VideoItemId);
        Assert.Equal(DaysOfWeekMask.Weekends, ordered[1].DaysOfWeekMask);
        Assert.Equal(videos[4].Id, ordered[2].VideoItemId);
        Assert.Equal(36_200, ordered[2].StartSecondOfDay);
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_NonOwner_ThrowsUnauthorizedAccessException()
    {
        var channel = await CreateChannelAsync(109, "owned-schedule");
        var videos = await SeedVideosAsync(("vid_x", "Video X", 300));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.SchedulePlaylistBlockAsync(
                channel.Id,
                OwnerTwoId,
                [videos[0].Id],
                startSecondOfDay: 0,
                daysMask: DaysOfWeekMask.EveryDay,
                replaceOverlaps: false));
    }

    [Fact]
    public async Task AddSingleSlotAsync_ValidatesTimeAndHandlesOverlapRejectionAndReplacement()
    {
        var channel = await CreateChannelAsync(110, "single-slot");
        var videos = await SeedVideosAsync(
            ("vid_prime", "Prime Video", 300),
            ("vid_override", "Override Video", 400));

        var added = await _sut.AddSingleSlotAsync(
            channel.Id,
            OwnerOneId,
            new SingleSlotFormModel
            {
                VideoItemId = videos[0].Id,
                StartTime = "20:00:00",
                DurationSeconds = 0, // falls back to video duration
                DaysOfWeekMask = DaysOfWeekMask.EveryDay,
                CustomTitle = "Prime Time Special"
            },
            replaceOverlaps: false);

        Assert.True(added.Success);
        Assert.Null(added.Error);

        var rejected = await _sut.AddSingleSlotAsync(
            channel.Id,
            OwnerOneId,
            new SingleSlotFormModel
            {
                VideoItemId = videos[1].Id,
                StartTime = "20:02",
                DurationSeconds = 240,
                DaysOfWeekMask = DaysOfWeekMask.Monday
            },
            replaceOverlaps: false);

        Assert.False(rejected.Success);
        Assert.NotNull(rejected.Error);

        var replaced = await _sut.AddSingleSlotAsync(
            channel.Id,
            OwnerOneId,
            new SingleSlotFormModel
            {
                VideoItemId = videos[1].Id,
                StartTime = "20:02",
                DurationSeconds = 240,
                DaysOfWeekMask = DaysOfWeekMask.Monday,
                CustomTitle = "Monday Override"
            },
            replaceOverlaps: true);

        Assert.True(replaced.Success);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Slots.Count);

        var original = Assert.Single(loaded.Slots, s => s.VideoItemId == videos[0].Id);
        Assert.Equal(DaysOfWeekMask.EveryDay & ~DaysOfWeekMask.Monday, original.DaysOfWeekMask);

        var overrideSlot = Assert.Single(loaded.Slots, s => s.VideoItemId == videos[1].Id);
        Assert.Equal(DaysOfWeekMask.Monday, overrideSlot.DaysOfWeekMask);
        Assert.Equal(72_120, overrideSlot.StartSecondOfDay);
        Assert.Equal(240, overrideSlot.DurationSeconds);
        Assert.Equal("Monday Override", overrideSlot.CustomTitle);
    }

    [Fact]
    public async Task DeleteSlotAsync_AndClearChannelScheduleAsync_EnforceOwnershipAndRemoveSlots()
    {
        var channel = await CreateChannelAsync(111, "delete-slots");
        var videos = await SeedVideosAsync(
            ("vid_d1", "Slot 1", 300),
            ("vid_d2", "Slot 2", 300));

        await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[0].Id, videos[1].Id],
            startSecondOfDay: 3_600,
            daysMask: DaysOfWeekMask.EveryDay,
            replaceOverlaps: false);

        var loadedBefore = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loadedBefore);
        var orderedBefore = loadedBefore.Slots.OrderBy(s => s.StartSecondOfDay).ToList();
        Assert.Equal(2, orderedBefore.Count);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.DeleteSlotAsync(channel.Id, orderedBefore[0].Id, OwnerTwoId));

        await _sut.DeleteSlotAsync(channel.Id, orderedBefore[0].Id, OwnerOneId);

        var loadedAfterDelete = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loadedAfterDelete);
        var remaining = Assert.Single(loadedAfterDelete.Slots);
        Assert.Equal(orderedBefore[1].Id, remaining.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.ClearChannelScheduleAsync(channel.Id, OwnerTwoId));

        await _sut.ClearChannelScheduleAsync(channel.Id, OwnerOneId);

        var loadedAfterClear = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loadedAfterClear);
        Assert.Empty(loadedAfterClear.Slots);
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_WithLoopToFillDay_TilesPlaylistAcross24Hours()
    {
        var channel = await CreateChannelAsync(112, "loop-24-7");
        var videos = await SeedVideosAsync(
            ("vid_l1", "Loop One", 300),
            ("vid_l2", "Loop Two", 600));

        // 900s combined per cycle -> 96 cycles = 86,400s (192 slots), wrapping past midnight.
        var result = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[0].Id, videos[1].Id],
            startSecondOfDay: 50_400,
            daysMask: DaysOfWeekMask.EveryDay,
            replaceOverlaps: true,
            loopToFillDay: true);

        Assert.True(result.Success);
        Assert.Null(result.Error);
        Assert.Equal(192, result.ScheduledCount);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        Assert.Equal(192, loaded.Slots.Count);
        Assert.Equal(86_400, loaded.Slots.Sum(s => s.DurationSeconds));

        var orderedByOrder = loaded.Slots.OrderBy(s => s.SortOrder).ToList();
        Assert.Equal(50_400, orderedByOrder[0].StartSecondOfDay);
        Assert.Equal(videos[0].Id, orderedByOrder[0].VideoItemId);
        Assert.Contains(orderedByOrder, s => s.StartSecondOfDay == 0 || s.StartSecondOfDay < 50_400);
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_WithLoopToFillDay_FillsFull24HoursWithoutGaps()
    {
        var channel = await CreateChannelAsync(113, "loop-cap");
        var videos = await SeedVideosAsync(("vid_cap", "Thousand Second Clip", 1000));

        // 86 * 1000s = 86,000s plus a capped 400s final slot fills all 86,400s cleanly.
        var result = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[0].Id],
            startSecondOfDay: 0,
            daysMask: DaysOfWeekMask.EveryDay,
            replaceOverlaps: true,
            loopToFillDay: true);

        Assert.True(result.Success);
        Assert.Equal(87, result.ScheduledCount);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        Assert.Equal(86_400, loaded.Slots.Sum(s => s.DurationSeconds));
        Assert.Equal(400, loaded.Slots.OrderBy(s => s.SortOrder).Last().DurationSeconds);
    }

    [Fact]
    public async Task GetRecentVideosAsync_ScopesByOwnerOrdersByRecencyAndRespectsLimit()
    {
        var seedDtos = new[]
        {
            new ImportedVideoDto("sys_seed", "System Seed Clip", "Blender", "https://i.ytimg.com/vi/sys_seed/hqdefault.jpg", 120)
        };
        await _sut.UpsertImportedVideosAsync(seedDtos, "PL_SEED", ownerId: null);

        var ownerTwoDtos = new[]
        {
            new ImportedVideoDto("owner2_vid", "OwnerTwo Exclusive", "Creator2", "https://i.ytimg.com/vi/owner2_vid/hqdefault.jpg", 150)
        };
        await _sut.UpsertImportedVideosAsync(ownerTwoDtos, "PL_O2", ownerId: OwnerTwoId);

        var ownerOneVideos = await _sut.UpsertImportedVideosAsync(
            [
                new ImportedVideoDto("vid_z", "Zulu Track", "Creator1", "https://i.ytimg.com/vi/vid_z/hqdefault.jpg", 120),
                new ImportedVideoDto("vid_a", "Alpha Track", "Creator1", "https://i.ytimg.com/vi/vid_a/hqdefault.jpg", 240)
            ],
            "PL_O1",
            ownerId: OwnerOneId);

        // Give ownerOneVideos deterministic distinct CreatedAtUtc timestamps for assertion.
        await using (var db = await _dbFactory.CreateDbContextAsync())
        {
            var z = await db.VideoItems.FirstAsync(v => v.Id == ownerOneVideos[0].Id);
            var a = await db.VideoItems.FirstAsync(v => v.Id == ownerOneVideos[1].Id);
            z.CreatedAtUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
            a.CreatedAtUtc = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
            await db.SaveChangesAsync();
        }

        var topThree = await _sut.GetRecentVideosAsync(ownerId: OwnerOneId, limit: 10);
        Assert.Equal(3, topThree.Count);
        Assert.Equal("Zulu Track", topThree[0].Title);
        Assert.Equal("Alpha Track", topThree[1].Title);
        Assert.Equal("System Seed Clip", topThree[2].Title);
        Assert.DoesNotContain(topThree, v => v.YouTubeVideoId == "owner2_vid");

        var topTwo = await _sut.GetRecentVideosAsync(ownerId: OwnerOneId, limit: 2);
        Assert.Equal(2, topTwo.Count);
        Assert.Equal("Zulu Track", topTwo[0].Title);
        Assert.Equal("Alpha Track", topTwo[1].Title);

        Assert.Empty(await _sut.GetRecentVideosAsync(ownerId: OwnerOneId, limit: 0));
    }

    [Fact]
    public async Task SchedulePlaylistBlockAsync_ReplaceOverlapsOnSingleDay_PreservesNonCollidingDays()
    {
        var channel = await CreateChannelAsync(114, "day-bit-subtract");
        var videos = await SeedVideosAsync(
            ("vid_wkdy", "Weekday Show", 600),
            ("vid_mon", "Monday Special", 600));

        await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[0].Id],
            startSecondOfDay: 36_000,
            daysMask: DaysOfWeekMask.Weekdays,
            replaceOverlaps: false);

        var replaced = await _sut.SchedulePlaylistBlockAsync(
            channel.Id,
            OwnerOneId,
            [videos[1].Id],
            startSecondOfDay: 36_000,
            daysMask: DaysOfWeekMask.Monday,
            replaceOverlaps: true);

        Assert.True(replaced.Success);

        var loaded = await _sut.GetChannelForEditorAsync(channel.Id, OwnerOneId);
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Slots.Count);

        var original = loaded.Slots.Single(s => s.VideoItemId == videos[0].Id);
        var mondaySlot = loaded.Slots.Single(s => s.VideoItemId == videos[1].Id);
        Assert.Equal(DaysOfWeekMask.Tuesday | DaysOfWeekMask.Wednesday | DaysOfWeekMask.Thursday | DaysOfWeekMask.Friday, original.DaysOfWeekMask);
        Assert.Equal(DaysOfWeekMask.Monday, mondaySlot.DaysOfWeekMask);
    }

    [Fact]
    public async Task Scheduling_OtherOwnersPrivateVideo_IsRejected()
    {
        var ownerOneChannel = await CreateChannelAsync(115, "idor-guard-channel");
        var ownerTwoVideos = await _sut.UpsertImportedVideosAsync(
            [new ImportedVideoDto("priv_vid_o2", "Owner Two Private Clip", "Creator2", "https://i.ytimg.com/vi/priv_vid_o2/hqdefault.jpg", 300)],
            "PL_O2_PRIV",
            ownerId: OwnerTwoId);

        var blockResult = await _sut.SchedulePlaylistBlockAsync(
            ownerOneChannel.Id,
            OwnerOneId,
            [ownerTwoVideos[0].Id],
            startSecondOfDay: 36_000,
            daysMask: DaysOfWeekMask.EveryDay,
            replaceOverlaps: false);

        Assert.False(blockResult.Success);
        Assert.Equal(0, blockResult.ScheduledCount);

        var singleResult = await _sut.AddSingleSlotAsync(
            ownerOneChannel.Id,
            OwnerOneId,
            new SingleSlotFormModel
            {
                VideoItemId = ownerTwoVideos[0].Id,
                StartTime = "10:00",
                DurationSeconds = 300,
                DaysOfWeekMask = DaysOfWeekMask.EveryDay
            },
            replaceOverlaps: false);

        Assert.False(singleResult.Success);
    }

    private Task<Channel> CreateChannelAsync(int number, string slug) =>
        _sut.CreateChannelAsync(OwnerOneId, new ChannelFormModel
        {
            ChannelNumber = number,
            Name = $"Channel {number}",
            Slug = slug,
            Category = "Tech",
            TimeZoneId = "Asia/Manila",
            IsPublic = true
        });

    private Task<IReadOnlyList<VideoItem>> SeedVideosAsync(params (string YtId, string Title, int Duration)[] items)
    {
        var dtos = items
            .Select(i => new ImportedVideoDto(i.YtId, i.Title, "Test Author", $"https://i.ytimg.com/vi/{i.YtId}/hqdefault.jpg", i.Duration))
            .ToList();
        return _sut.UpsertImportedVideosAsync(dtos, "PL_TEST");
    }

    private sealed class TestDbContextFactory(DbContextOptions<ApplicationDbContext> options)
        : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);

        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }

    private sealed class StubScheduleEngine : IBroadcastScheduleEngine
    {
        private const int SecondsPerDay = 86_400;

        public BroadcastState GetBroadcastState(Channel channel, IReadOnlyList<ScheduleSlot> slots, DateTimeOffset utcNow) =>
            throw new NotSupportedException("Broadcast state calculation is tested on the broadcast-engine branch.");

        public IReadOnlyList<ScheduleSlot> BuildSequentialSlots(
            Guid channelId,
            IReadOnlyList<VideoItem> videos,
            int startSecondOfDay,
            DaysOfWeekMask daysMask,
            int startingSortOrder = 0)
        {
            var result = new List<ScheduleSlot>();
            var cursor = Math.Clamp(startSecondOfDay, 0, SecondsPerDay - 1);
            var totalBlockSeconds = 0;
            var sortOrder = startingSortOrder;

            foreach (var video in videos)
            {
                if (video.DurationSeconds <= 0 || totalBlockSeconds + video.DurationSeconds > SecondsPerDay)
                {
                    break;
                }

                result.Add(new ScheduleSlot
                {
                    Id = Guid.NewGuid(),
                    ChannelId = channelId,
                    VideoItemId = video.Id,
                    DaysOfWeekMask = daysMask.ShiftDays(cursor / SecondsPerDay),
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
            var conflicts = new List<SlotOverlapConflict>();

            foreach (var existing in existingSlots)
            {
                var existingEnd = existing.StartSecondOfDay + existing.DurationSeconds;

                foreach (var candidate in candidateSlots)
                {
                    var overlappingDays = existing.DaysOfWeekMask & candidate.DaysOfWeekMask;
                    if (overlappingDays == DaysOfWeekMask.None)
                    {
                        continue;
                    }

                    var candidateEnd = candidate.StartSecondOfDay + candidate.DurationSeconds;
                    if (existing.StartSecondOfDay < candidateEnd && candidate.StartSecondOfDay < existingEnd)
                    {
                        conflicts.Add(new SlotOverlapConflict(existing, candidate, overlappingDays));
                    }
                }
            }

            return conflicts;
        }
    }
}
