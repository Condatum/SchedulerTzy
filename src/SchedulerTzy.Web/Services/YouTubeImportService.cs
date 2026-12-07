using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Caching.Distributed;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Services.Abstractions;
using YoutubeExplode;
using YoutubeExplode.Common;
using YoutubeExplode.Exceptions;
using YoutubeExplode.Playlists;
using YoutubeExplode.Videos;

namespace SchedulerTzy.Web.Services;

/// <summary>
/// Extracts playlist and video metadata from YouTube without an API key and caches results in Redis/IDistributedCache.
/// </summary>
public sealed class YouTubeImportService : IYouTubeImportService
{
    private const int MaxPlaylistItems = 100;
    private const int MaxVideoLookupConcurrency = 4;

    private static readonly HttpClient FallbackHttpClient = new(
        new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly DistributedCacheEntryOptions CacheEntryOptions = new()
    {
        SlidingExpiration = TimeSpan.FromHours(6),
        AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6)
    };

    private readonly IDistributedCache _cache;
    private readonly ILogger<YouTubeImportService> _logger;
    private readonly IHttpClientFactory? _httpClientFactory;

    public YouTubeImportService(
        IDistributedCache cache,
        ILogger<YouTubeImportService> logger,
        IHttpClientFactory? httpClientFactory = null)
    {
        _cache = cache;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public async Task<PlaylistImportResult> ImportFromUrlAsync(string urlOrId, CancellationToken cancellationToken = default)
    {
        var parsed = YouTubeUrlParser.Parse(urlOrId);
        if (!parsed.IsValid)
        {
            return Failure(!string.IsNullOrWhiteSpace(parsed.ErrorHint)
                ? parsed.ErrorHint
                : "Please enter a valid YouTube playlist or video URL (or ID).");
        }

        var cacheKey = BuildCacheKey(parsed);
        var cachedResult = await TryReadCacheAsync(cacheKey, cancellationToken);
        if (cachedResult is not null)
        {
            return cachedResult;
        }

        try
        {
            var httpClient = _httpClientFactory?.CreateClient(nameof(YouTubeImportService)) ?? FallbackHttpClient;
            var youtube = new YoutubeClient(httpClient);

            PlaylistImportResult result;
            var usedFallbackVideo = false;

            if (parsed.Kind == YouTubeInputKind.Playlist)
            {
                (result, usedFallbackVideo) = await ImportPlaylistWithFallbackAsync(youtube, parsed, cancellationToken);
            }
            else if (parsed.Kind == YouTubeInputKind.Video)
            {
                result = await ImportSingleVideoAsync(youtube, parsed.Id, cancellationToken);
            }
            else
            {
                result = Failure("Unsupported YouTube link type.");
            }

            if (result.Success && !usedFallbackVideo)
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

    private async Task<(PlaylistImportResult Result, bool UsedFallbackVideo)> ImportPlaylistWithFallbackAsync(
        YoutubeClient youtube,
        YouTubeParseResult parsed,
        CancellationToken cancellationToken)
    {
        PlaylistImportResult? playlistResult = null;
        Exception? playlistException = null;

        try
        {
            playlistResult = await ImportPlaylistAsync(youtube, parsed.Id, cancellationToken);
            if (playlistResult.Success)
            {
                return (playlistResult, false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!string.IsNullOrWhiteSpace(parsed.FallbackVideoId))
        {
            playlistException = ex;
            _logger.LogWarning(ex, "Playlist {PlaylistId} failed; falling back to linked video {VideoId}.", parsed.Id, parsed.FallbackVideoId);
        }

        if (!string.IsNullOrWhiteSpace(parsed.FallbackVideoId))
        {
            _logger.LogInformation(
                "Falling back from playlist {PlaylistId} to linked video {VideoId}.",
                parsed.Id,
                parsed.FallbackVideoId);

            var singleResult = await ImportSingleVideoAsync(youtube, parsed.FallbackVideoId, cancellationToken);
            if (singleResult.Success)
            {
                return (
                    singleResult with
                    {
                        SourceTitle = $"{singleResult.SourceTitle} (playlist unavailable — imported linked video)"
                    },
                    true);
            }
        }

        if (playlistException is not null)
        {
            throw playlistException;
        }

        return (playlistResult ?? Failure("Unable to import that YouTube playlist.", parsed.Id), false);
    }

    private async Task<PlaylistImportResult> ImportPlaylistAsync(
        YoutubeClient youtube,
        string playlistId,
        CancellationToken cancellationToken)
    {
        var sourceTitle = $"YouTube Playlist ({playlistId})";
        try
        {
            var playlist = await youtube.Playlists.GetAsync(playlistId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(playlist.Title))
            {
                sourceTitle = playlist.Title;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch playlist metadata for {PlaylistId}; continuing with fallback title.", playlistId);
        }

        var playlistVideos = new List<PlaylistVideo>();
        var explodeListFailed = false;
        try
        {
            await foreach (var video in youtube.Playlists.GetVideosAsync(playlistId, cancellationToken))
            {
                playlistVideos.Add(video);
                if (playlistVideos.Count >= MaxPlaylistItems)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            explodeListFailed = true;
            _logger.LogWarning(ex, "YoutubeExplode could not list videos for playlist {PlaylistId}; trying Atom feed fallback.", playlistId);
        }

        using var semaphore = new SemaphoreSlim(MaxVideoLookupConcurrency, MaxVideoLookupConcurrency);
        ImportedVideoDto?[] resolved;

        if (playlistVideos.Count > 0)
        {
            var tasks = playlistVideos
                .Select(item => ResolvePlaylistVideoAsync(youtube, item, semaphore, cancellationToken))
                .ToArray();
            resolved = await Task.WhenAll(tasks);
        }
        else
        {
            var (atomTitle, atomEntries, atomFailed) = await TryFetchAtomFeedAsync(playlistId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(atomTitle)
                && string.Equals(sourceTitle, $"YouTube Playlist ({playlistId})", StringComparison.Ordinal))
            {
                sourceTitle = atomTitle;
            }

            if (atomEntries.Count == 0)
            {
                return new PlaylistImportResult(
                    Success: false,
                    PlaylistId: playlistId,
                    SourceTitle: sourceTitle,
                    Videos: Array.Empty<ImportedVideoDto>(),
                    SkippedCount: 0,
                    ErrorMessage: (explodeListFailed || atomFailed)
                        ? "That YouTube playlist is unavailable, private, or could not be loaded."
                        : "This playlist contains no videos.");
            }

            var atomTasks = atomEntries
                .Select(entry => FetchAndBuildVideoDtoAsync(
                    youtube,
                    VideoId.Parse(entry.VideoId),
                    entry.Title,
                    entry.Author,
                    semaphore,
                    cancellationToken))
                .ToArray();
            resolved = await Task.WhenAll(atomTasks);
        }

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

    private Task<ImportedVideoDto?> ResolvePlaylistVideoAsync(
        YoutubeClient youtube,
        PlaylistVideo item,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        if (item.Duration is { } knownDuration && knownDuration > TimeSpan.Zero)
        {
            return Task.FromResult<ImportedVideoDto?>(BuildVideoDto(
                item.Id.Value,
                item.Title,
                item.Author?.ChannelTitle,
                item.Thumbnails,
                knownDuration));
        }

        return FetchAndBuildVideoDtoAsync(
            youtube,
            item.Id,
            item.Title,
            item.Author?.ChannelTitle,
            semaphore,
            cancellationToken);
    }

    private async Task<ImportedVideoDto?> FetchAndBuildVideoDtoAsync(
        YoutubeClient youtube,
        VideoId videoId,
        string? fallbackTitle,
        string? fallbackAuthor,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var video = await youtube.Videos.GetAsync(videoId, cancellationToken);
            if (video.Duration is not { } resolvedDuration || resolvedDuration <= TimeSpan.Zero)
            {
                _logger.LogWarning("Skipping playlist video {VideoId} with missing or zero duration.", videoId.Value);
                return null;
            }

            return BuildVideoDto(
                video.Id.Value,
                string.IsNullOrWhiteSpace(video.Title) ? fallbackTitle : video.Title,
                string.IsNullOrWhiteSpace(video.Author?.ChannelTitle) ? fallbackAuthor : video.Author.ChannelTitle,
                video.Thumbnails,
                resolvedDuration);
        }
        catch (YoutubeExplodeException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Skipping unavailable or unplayable playlist video {VideoId}.", videoId.Value);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Skipping playlist video {VideoId} due to metadata lookup error.", videoId.Value);
            return null;
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task<(string? FeedTitle, IReadOnlyList<AtomPlaylistEntry> Entries, bool Failed)> TryFetchAtomFeedAsync(
        string playlistId,
        CancellationToken cancellationToken)
    {
        var feedUrl = $"https://www.youtube.com/feeds/videos.xml?playlist_id={Uri.EscapeDataString(playlistId)}";
        try
        {
            var httpClient = _httpClientFactory?.CreateClient(nameof(YouTubeImportService)) ?? FallbackHttpClient;
            using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
            request.Headers.Accept.ParseAdd("application/atom+xml, application/xml, text/xml");

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Atom feed fallback returned status {StatusCode} for playlist {PlaylistId}.",
                    (int)response.StatusCode,
                    playlistId);
                return (null, Array.Empty<AtomPlaylistEntry>(), true);
            }

            var xmlContent = await response.Content.ReadAsStringAsync(cancellationToken);
            var (title, entries) = ParseAtomFeedXml(xmlContent, MaxPlaylistItems);
            return (title, entries, false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Atom feed fallback failed for playlist {PlaylistId}.", playlistId);
            return (null, Array.Empty<AtomPlaylistEntry>(), true);
        }
    }

    internal sealed record AtomPlaylistEntry(string VideoId, string? Title, string? Author);

    internal static (string? FeedTitle, IReadOnlyList<AtomPlaylistEntry> Entries) ParseAtomFeedXml(
        string xmlContent,
        int maxItems = MaxPlaylistItems)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            return (null, Array.Empty<AtomPlaylistEntry>());
        }

        using var stringReader = new StringReader(xmlContent);
        using var xmlReader = XmlReader.Create(stringReader, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit
        });

        var doc = XDocument.Load(xmlReader, LoadOptions.None);
        var root = doc.Root;
        if (root is null)
        {
            return (null, Array.Empty<AtomPlaylistEntry>());
        }

        XNamespace atomNs = "http://www.w3.org/2005/Atom";
        XNamespace ytNs = "http://www.youtube.com/xml/schemas/2015";

        var feedTitle = root.Element(atomNs + "title")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(feedTitle))
        {
            feedTitle = null;
        }

        var entries = new List<AtomPlaylistEntry>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in root.Elements(atomNs + "entry"))
        {
            var rawVideoId = entry.Element(ytNs + "videoId")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(rawVideoId))
            {
                var atomId = entry.Element(atomNs + "id")?.Value?.Trim();
                if (!string.IsNullOrEmpty(atomId) && atomId.StartsWith("yt:video:", StringComparison.OrdinalIgnoreCase))
                {
                    rawVideoId = atomId["yt:video:".Length..].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(rawVideoId) || VideoId.TryParse(rawVideoId) is not { } validVideoId)
            {
                continue;
            }

            if (!seenIds.Add(validVideoId.Value))
            {
                continue;
            }

            var title = entry.Element(atomNs + "title")?.Value?.Trim();
            var author = entry.Element(atomNs + "author")?.Element(atomNs + "name")?.Value?.Trim();

            entries.Add(new AtomPlaylistEntry(validVideoId.Value, title, author));
            if (entries.Count >= maxItems)
            {
                break;
            }
        }

        return (feedTitle, entries);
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
