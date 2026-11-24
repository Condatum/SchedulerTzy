using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Web.Data;

/// <summary>
/// Applies pending EF Core migrations and seeds deterministic 24/7 public demo channels on first startup.
/// </summary>
public static class DatabaseInitializer
{
    private const int SecondsPerDay = 86_400;
    private const int FourAmSeconds = 4 * 3_600;
    private const int FourThirtyAmSeconds = (4 * 3_600) + (30 * 60);

    private sealed record SeedVideoSpec(
        string YouTubeVideoId,
        string Title,
        string Author,
        int DurationSeconds);

    private static readonly SeedVideoSpec[] BlenderCinemaSpecs =
    [
        new("aqz-KE-bpKQ", "Big Buck Bunny", "Blender Foundation", 596),
        new("eRsGyueVLvQ", "Sintel", "Blender Foundation", 888),
        new("R6MlUcmOul8", "Tears of Steel", "Blender Foundation", 734),
        new("WhWc3b3KhnY", "Spring", "Blender Foundation", 464),
        new("Y-rmzh0PI3c", "Cosmos Laundromat", "Blender Foundation", 731),
        new("UXqq0ZvbOnk", "CHARGE", "Blender Foundation", 225),
        new("u9lj-c29dxI", "Wing It!", "Blender Foundation", 208)
    ];

    private static readonly SeedVideoSpec[] RetroTechSpecs =
    [
        new("bBC-nXj3Ng4", "But how does bitcoin actually work?", "3Blue1Brown", 1581),
        new("aircAruvnKk", "But what is a neural network?", "3Blue1Brown", 1153),
        new("spUNpyF58BY", "But what is the Fourier Transform?", "3Blue1Brown", 1256),
        new("rStL7niR7gs", "The Rules for Rulers", "CGP Grey", 1155),
        new("M7lc1UVf-VE", "YouTube Developers Live", "Google for Developers", 1352)
    ];

    /// <summary>
    /// Migrates the database and seeds initial public broadcast channels if none exist.
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetService<IDbContextFactory<ApplicationDbContext>>();
        if (factory is not null)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await InitializeWithContextAsync(db, ct);
            return;
        }

        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await InitializeWithContextAsync(dbContext, ct);
    }

    private static async Task InitializeWithContextAsync(ApplicationDbContext db, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            // Serialize migrations & first-boot seed across concurrent container replicas.
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_lock(72491021);", ct);
                try
                {
                    await MigrateAndSeedAsync(db, ct);
                }
                finally
                {
                    await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock(72491021);", CancellationToken.None);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        else
        {
            await MigrateAndSeedAsync(db, ct);
        }
    }

    private static async Task MigrateAndSeedAsync(ApplicationDbContext db, CancellationToken ct)
    {
        await db.Database.MigrateAsync(ct);

        if (await db.Channels.AnyAsync(ct))
        {
            return;
        }

        var existingVideos = await db.VideoItems
            .Where(v => v.OwnerId == null)
            .ToListAsync(ct);
        var videosByYtId = new Dictionary<string, VideoItem>(StringComparer.Ordinal);
        foreach (var existing in existingVideos)
        {
            videosByYtId.TryAdd(existing.YouTubeVideoId, existing);
        }

        var blenderVideos = ResolveOrCreateVideos(db, videosByYtId, BlenderCinemaSpecs);
        var retroTechVideos = ResolveOrCreateVideos(db, videosByYtId, RetroTechSpecs);

        var ch101 = new Channel
        {
            Id = Guid.NewGuid(),
            ChannelNumber = 101,
            Name = "Blender Open Cinema",
            Slug = "blender-open-cinema",
            Description = "Continuous 24/7 showcase of Blender Foundation open-source animated films and sci-fi shorts.",
            Category = "Animation & Sci-Fi",
            TimeZoneId = "Asia/Manila",
            IsPublic = true,
            OwnerId = null,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        var ch102 = new Channel
        {
            Id = Guid.NewGuid(),
            ChannelNumber = 102,
            Name = "Retro Tech & Space",
            Slug = "retro-tech-space",
            Description = "Deep-dive science, math, and classic developer broadcasts with scheduled 04:00–04:30 off-air maintenance.",
            Category = "Science & Tech",
            TimeZoneId = "Asia/Manila",
            IsPublic = true,
            OwnerId = null,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        var slots = new List<ScheduleSlot>();
        var (ch101Slots, _) = TileBlock(ch101.Id, blenderVideos, 0, SecondsPerDay, 0);
        slots.AddRange(ch101Slots);

        var (ch102MorningSlots, nextSortOrder) = TileBlock(ch102.Id, retroTechVideos, 0, FourAmSeconds, 0);
        slots.AddRange(ch102MorningSlots);

        var (ch102DaySlots, _) = TileBlock(ch102.Id, retroTechVideos, FourThirtyAmSeconds, SecondsPerDay, nextSortOrder);
        slots.AddRange(ch102DaySlots);

        await db.Channels.AddRangeAsync([ch101, ch102], ct);
        await db.ScheduleSlots.AddRangeAsync(slots, ct);
        await db.SaveChangesAsync(ct);
    }

    private static List<VideoItem> ResolveOrCreateVideos(
        ApplicationDbContext db,
        Dictionary<string, VideoItem> videosByYtId,
        IEnumerable<SeedVideoSpec> specs)
    {
        var items = new List<VideoItem>();
        foreach (var spec in specs)
        {
            if (!videosByYtId.TryGetValue(spec.YouTubeVideoId, out var video))
            {
                video = new VideoItem
                {
                    Id = Guid.NewGuid(),
                    YouTubeVideoId = spec.YouTubeVideoId,
                    Title = spec.Title,
                    Author = spec.Author,
                    ThumbnailUrl = $"https://i.ytimg.com/vi/{spec.YouTubeVideoId}/hqdefault.jpg",
                    DurationSeconds = spec.DurationSeconds,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                };

                db.VideoItems.Add(video);
                videosByYtId[spec.YouTubeVideoId] = video;
            }

            items.Add(video);
        }

        return items;
    }

    private static (List<ScheduleSlot> Slots, int NextSortOrder) TileBlock(
        Guid channelId,
        IReadOnlyList<VideoItem> playlist,
        int windowStartSeconds,
        int windowEndSeconds,
        int startingSortOrder)
    {
        var slots = new List<ScheduleSlot>();
        var cursor = windowStartSeconds;
        var sortOrder = startingSortOrder;
        var index = 0;

        while (cursor < windowEndSeconds)
        {
            var video = playlist[index % playlist.Count];
            var remaining = windowEndSeconds - cursor;
            var duration = Math.Min(video.DurationSeconds, remaining);
            if (duration <= 0)
            {
                break;
            }

            slots.Add(new ScheduleSlot
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                VideoItemId = video.Id,
                DaysOfWeekMask = DaysOfWeekMask.EveryDay,
                StartSecondOfDay = cursor,
                DurationSeconds = duration,
                SortOrder = sortOrder++
            });

            cursor += duration;
            index++;
        }

        return (slots, sortOrder);
    }
}
