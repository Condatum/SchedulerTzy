using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services.Abstractions;
using YoutubeExplode;
using YoutubeExplode.Common;
using YoutubeExplode.Exceptions;
using YoutubeExplode.Playlists;

namespace SchedulerTzy.Web.Services;

/// <summary>
/// Extracts playlist and video metadata from YouTube without an API key and caches results in Redis/IDistributedCache.
/// </summary>
public sealed class YouTubeImportService : IYouTubeImportService
{
    private const int MaxPlaylistItems = 100;
    private const int MaxVideoLookupConcurrency = 4;

    private static readonly DistributedCacheEntryOptions CacheEntryOptions = new()
    {
        SlidingExpiration = TimeSpan.FromHours(6),
        AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6)
    };

    private readonly IDistributedCache _cache;
    private readonly ILogger<YouTubeImportService> _logger;

    public YouTubeImportService(IDistributedCache cache, ILogger<YouTubeImportService> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<PlaylistImportResult> ImportFromUrlAsync(string urlOrId, CancellationToken cancellationToken = default)
    {
        var parsed = YouTubeUrlParser.Parse(urlOrId);
        if (!parsed.IsValid)
        {
            return Failure("Please enter a valid YouTube playlist or video URL (or ID).");
        }

        var cacheKey = BuildCacheKey(parsed);
        var cachedResult = await TryReadCacheAsync(cacheKey, cancellationToken);
        if (cachedResult is not null)
        {
            return cachedResult;
        }

        try
        {
            using var youtube = new YoutubeClient();

            var result = parsed.Kind switch
            {
                YouTubeInputKind.Playlist => await ImportPlaylistAsync(youtube, parsed.Id, cancellationToken),
                YouTubeInputKind.Video => await ImportSingleVideoAsync(youtube, parsed.Id, cancellationToken),
                _ => Failure("Unsupported YouTube link type.")
            };

            if (result.Success)
            {
                await TryWriteCacheAsync(cacheKey, result, cancellationToken);
            }

            return result;
        }
        catch (PlaylistUnavailableException ex)
        {
            _logger.LogWarning(ex, "YouTube playlist {PlaylistId} is unavailable.", parsed.Id);
            return Failure("That YouTube playlist is unavailable, private, or does not exist.", parsed.Id);
        }
        catch (VideoUnavailableException ex)
        {
            _logger.LogWarning(ex, "YouTube video {VideoId} is unavailable.", parsed.Id);
            return Failure("That YouTube video is unavailable, private, or has been removed.");
        }
        catch (VideoUnplayableException ex)
        {
            _logger.LogWarning(ex, "YouTube video {VideoId} is unplayable.", parsed.Id);
            return Failure("That YouTube video cannot be played or imported.");
        }
        catch (RequestLimitExceededException ex)
        {
            _logger.LogWarning(ex, "YouTube rate limit exceeded while importing {Kind} {Id}.", parsed.Kind, parsed.Id);
            return Failure("YouTube temporarily rate-limited requests. Please try again in a few minutes.");
        }
        catch (YoutubeExplodeException ex)
        {
            _logger.LogWarning(ex, "YouTube import failed for {Kind} {Id}.", parsed.Kind, parsed.Id);
            return Failure("Unable to retrieve metadata from YouTube for that link.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Network error importing YouTube {Kind} {Id}.", parsed.Kind, parsed.Id);
            return Failure("Network error while contacting YouTube. Please check your connection and try again.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("YouTube import cancelled for {Kind} {Id}.", parsed.Kind, parsed.Id);
            return Failure("YouTube import was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error importing YouTube {Kind} {Id}.", parsed.Kind, parsed.Id);
            return Failure("An unexpected error occurred while importing from YouTube.");
        }
    }

    private async Task<PlaylistImportResult> ImportPlaylistAsync(
        YoutubeClient youtube,
        string playlistId,
        CancellationToken cancellationToken)
    {
        var playlist = await youtube.Playlists.GetAsync(playlistId, cancellationToken);
        var sourceTitle = string.IsNullOrWhiteSpace(playlist.Title)
            ? $"Playlist {playlistId}"
            : playlist.Title;

        var playlistVideos = new List<PlaylistVideo>();
        await foreach (var video in youtube.Playlists.GetVideosAsync(playlistId, cancellationToken))
        {
            playlistVideos.Add(video);
            if (playlistVideos.Count >= MaxPlaylistItems)
            {
                break;
            }
        }

        if (playlistVideos.Count == 0)
        {
            return new PlaylistImportResult(
                Success: false,
                PlaylistId: playlistId,
                SourceTitle: sourceTitle,
                Videos: Array.Empty<ImportedVideoDto>(),
                SkippedCount: 0,
                ErrorMessage: "This playlist contains no videos.");
        }

        using var semaphore = new SemaphoreSlim(MaxVideoLookupConcurrency, MaxVideoLookupConcurrency);
        var tasks = playlistVideos
            .Select(item => ResolvePlaylistVideoAsync(youtube, item, semaphore, cancellationToken))
            .ToArray();

        var resolved = await Task.WhenAll(tasks);

        var videos = new List<ImportedVideoDto>(resolved.Length);
        var skippedCount = 0;

        foreach (var dto in resolved)
        {
            if (dto is null)
            {
                skippedCount++;
            }
            else
            {
                videos.Add(dto);
            }
        }

        if (videos.Count == 0)
        {
            return new PlaylistImportResult(
                Success: false,
                PlaylistId: playlistId,
                SourceTitle: sourceTitle,
                Videos: Array.Empty<ImportedVideoDto>(),
                SkippedCount: skippedCount,
                ErrorMessage: "No playable videos with a valid duration were found in this playlist.");
        }

        return new PlaylistImportResult(
            Success: true,
            PlaylistId: playlistId,
            SourceTitle: sourceTitle,
            Videos: videos,
            SkippedCount: skippedCount,
            ErrorMessage: null);
    }

    private async Task<ImportedVideoDto?> ResolvePlaylistVideoAsync(
        YoutubeClient youtube,
        PlaylistVideo item,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        if (item.Duration is { } knownDuration && knownDuration > TimeSpan.Zero)
        {
            return BuildVideoDto(
                item.Id.Value,
                item.Title,
                item.Author?.ChannelTitle,
                item.Thumbnails,
                knownDuration);
        }

        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var video = await youtube.Videos.GetAsync(item.Id, cancellationToken);
            if (video.Duration is not { } resolvedDuration || resolvedDuration <= TimeSpan.Zero)
            {
                return null;
            }

            return BuildVideoDto(
                video.Id.Value,
                video.Title,
                video.Author?.ChannelTitle,
                video.Thumbnails,
                resolvedDuration);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Skipping unavailable or unplayable playlist video {VideoId}.", item.Id.Value);
            return null;
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static async Task<PlaylistImportResult> ImportSingleVideoAsync(
        YoutubeClient youtube,
        string videoId,
        CancellationToken cancellationToken)
    {
        var video = await youtube.Videos.GetAsync(videoId, cancellationToken);
        if (video.Duration is not { } duration || duration <= TimeSpan.Zero)
        {
            return new PlaylistImportResult(
                Success: false,
                PlaylistId: null,
                SourceTitle: video.Title ?? string.Empty,
                Videos: Array.Empty<ImportedVideoDto>(),
                SkippedCount: 1,
                ErrorMessage: "Live streams or videos without a valid duration cannot be scheduled.");
        }

        var dto = BuildVideoDto(
            video.Id.Value,
            video.Title,
            video.Author?.ChannelTitle,
            video.Thumbnails,
            duration);

        return new PlaylistImportResult(
            Success: true,
            PlaylistId: null,
            SourceTitle: dto.Title,
            Videos: [dto],
            SkippedCount: 0,
            ErrorMessage: null);
    }

    private static ImportedVideoDto BuildVideoDto(
        string videoId,
        string? title,
        string? author,
        IEnumerable<Thumbnail>? thumbnails,
        TimeSpan duration)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? $"Video {videoId}" : title.Trim();
        var safeAuthor = string.IsNullOrWhiteSpace(author) ? "Unknown Channel" : author.Trim();
        var thumbnailUrl = thumbnails?.TryGetWithHighestResolution()?.Url;
        if (string.IsNullOrWhiteSpace(thumbnailUrl))
        {
            thumbnailUrl = $"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg";
        }

        var durationSeconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero));

        return new ImportedVideoDto(
            YouTubeVideoId: videoId,
            Title: safeTitle,
            Author: safeAuthor,
            ThumbnailUrl: thumbnailUrl,
            DurationSeconds: durationSeconds);
    }

    private static string BuildCacheKey(YouTubeParseResult parsed) =>
        $"yt:import:{parsed.Kind.ToString().ToLowerInvariant()}:{parsed.Id}";

    private async Task<PlaylistImportResult?> TryReadCacheAsync(string cacheKey, CancellationToken cancellationToken)
    {
        try
        {
            var json = await _cache.GetStringAsync(cacheKey, cancellationToken);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            var cached = JsonSerializer.Deserialize<PlaylistImportResult>(json);
            return cached is { Success: true } ? cached : null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Distributed cache read failed for key {CacheKey}; proceeding without cache.", cacheKey);
            return null;
        }
    }

    private async Task TryWriteCacheAsync(string cacheKey, PlaylistImportResult result, CancellationToken cancellationToken)
    {
        try
        {
            var json = JsonSerializer.Serialize(result);
            await _cache.SetStringAsync(cacheKey, json, CacheEntryOptions, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Distributed cache write failed for key {CacheKey}; continuing without caching.", cacheKey);
        }
    }

    private static PlaylistImportResult Failure(string errorMessage, string? playlistId = null) =>
        new(
            Success: false,
            PlaylistId: playlistId,
            SourceTitle: string.Empty,
            Videos: Array.Empty<ImportedVideoDto>(),
            SkippedCount: 0,
            ErrorMessage: errorMessage);
}
