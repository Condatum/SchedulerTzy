using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using YoutubeExplode.Playlists;
using YoutubeExplode.Videos;

namespace SchedulerTzy.Web.Services;

/// <summary>
/// Classification for a user-supplied YouTube URL or identifier.
/// </summary>
public enum YouTubeInputKind
{
    Invalid = 0,
    Playlist = 1,
    Video = 2
}

/// <summary>
/// Parsed classification and canonical identifier extracted from a YouTube URL or ID.
/// </summary>
public readonly record struct YouTubeParseResult(YouTubeInputKind Kind, string Id)
{
    public bool IsValid => Kind != YouTubeInputKind.Invalid && !string.IsNullOrEmpty(Id);

    public static YouTubeParseResult Invalid => new(YouTubeInputKind.Invalid, string.Empty);
}

/// <summary>
/// Parses YouTube playlist/video URLs and raw IDs into canonical identifiers.
/// </summary>
public static partial class YouTubeUrlParser
{
    private static readonly string[] SupportedPlaylistPrefixes = ["PL", "UU", "OL", "FL"];

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex VideoIdRegex();

    [GeneratedRegex("^PL[A-Za-z0-9_-]{11,}$", RegexOptions.CultureInvariant)]
    private static partial Regex RawPlaylistIdRegex();

    [GeneratedRegex("^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PlaylistIdCharsRegex();

    /// <summary>
    /// Classifies a YouTube URL or raw ID as a Playlist, Video, or Invalid input.
    /// </summary>
    public static YouTubeParseResult Parse(string? urlOrId)
    {
        if (string.IsNullOrWhiteSpace(urlOrId))
        {
            return YouTubeParseResult.Invalid;
        }

        var trimmed = urlOrId.Trim();

        if (TryParseRawId(trimmed, out var rawResult))
        {
            return rawResult;
        }

        if (!TryCreateYouTubeUri(trimmed, out var uri))
        {
            return YouTubeParseResult.Invalid;
        }

        var query = QueryHelpers.ParseQuery(uri.Query);
        var listParam = query.TryGetValue("list", out var listValues)
            ? listValues.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim()
            : null;
        var vParam = query.TryGetValue("v", out var vValues)
            ? vValues.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim()
            : null;

        var candidateVideoId = ExtractVideoIdFromUri(uri, vParam);
        var hasValidVideo = TryValidateVideoId(candidateVideoId, out var canonicalVideoId);

        if (!string.IsNullOrEmpty(listParam))
        {
            // YouTube Mix playlists (RD...) are dynamic radio mixes and cannot be imported as static playlists.
            if (listParam.StartsWith("RD", StringComparison.OrdinalIgnoreCase))
            {
                return hasValidVideo
                    ? new YouTubeParseResult(YouTubeInputKind.Video, canonicalVideoId)
                    : YouTubeParseResult.Invalid;
            }

            if (TryValidatePlaylistId(listParam, out var canonicalPlaylistId))
            {
                return new YouTubeParseResult(YouTubeInputKind.Playlist, canonicalPlaylistId);
            }

            return hasValidVideo
                ? new YouTubeParseResult(YouTubeInputKind.Video, canonicalVideoId)
                : YouTubeParseResult.Invalid;
        }

        return hasValidVideo
            ? new YouTubeParseResult(YouTubeInputKind.Video, canonicalVideoId)
            : YouTubeParseResult.Invalid;
    }

    private static bool TryParseRawId(string input, out YouTubeParseResult result)
    {
        if (RawPlaylistIdRegex().IsMatch(input) && PlaylistId.TryParse(input) is { } playlistId)
        {
            result = new YouTubeParseResult(YouTubeInputKind.Playlist, playlistId.Value);
            return true;
        }

        if (VideoIdRegex().IsMatch(input) && VideoId.TryParse(input) is { } videoId)
        {
            result = new YouTubeParseResult(YouTubeInputKind.Video, videoId.Value);
            return true;
        }

        result = YouTubeParseResult.Invalid;
        return false;
    }

    private static bool TryCreateYouTubeUri(string input, out Uri uri)
    {
        if (Uri.TryCreate(input, UriKind.Absolute, out var parsed)
            && (parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && IsYouTubeHost(parsed.Host))
        {
            uri = parsed;
            return true;
        }

        // Allow schemeless URLs like "youtube.com/watch?v=..." or "youtu.be/..."
        // while rejecting non-HTTP schemes like "javascript:..." or "ftp://...".
        if (!input.Contains("://", StringComparison.Ordinal)
            && !input.Contains(':', StringComparison.Ordinal)
            && (input.Contains('.', StringComparison.Ordinal) || input.Contains('/', StringComparison.Ordinal))
            && Uri.TryCreate($"https://{input}", UriKind.Absolute, out var schemeless)
            && IsYouTubeHost(schemeless.Host))
        {
            uri = schemeless;
            return true;
        }

        uri = null!;
        return false;
    }

    private static bool IsYouTubeHost(string host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        return host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)
            || host.Equals("www.youtu.be", StringComparison.OrdinalIgnoreCase)
            || host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("www.youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractVideoIdFromUri(Uri uri, string? vParam)
    {
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("www.youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length == 1)
            {
                return segments[0];
            }

            return segments.Length == 0 ? vParam : null;
        }

        if (segments.Length >= 1 && segments[0].Equals("watch", StringComparison.OrdinalIgnoreCase))
        {
            return vParam;
        }

        if (segments.Length == 2)
        {
            var route = segments[0];
            if (route.Equals("shorts", StringComparison.OrdinalIgnoreCase)
                || route.Equals("live", StringComparison.OrdinalIgnoreCase)
                || route.Equals("v", StringComparison.OrdinalIgnoreCase))
            {
                return segments[1];
            }

            if (route.Equals("embed", StringComparison.OrdinalIgnoreCase)
                && !segments[1].Equals("videoseries", StringComparison.OrdinalIgnoreCase))
            {
                return segments[1];
            }
        }

        return null;
    }

    private static bool TryValidateVideoId(string? candidate, out string canonicalId)
    {
        if (!string.IsNullOrWhiteSpace(candidate)
            && VideoIdRegex().IsMatch(candidate)
            && VideoId.TryParse(candidate) is { } parsed)
        {
            canonicalId = parsed.Value;
            return true;
        }

        canonicalId = string.Empty;
        return false;
    }

    private static bool TryValidatePlaylistId(string? candidate, out string canonicalId)
    {
        if (!string.IsNullOrWhiteSpace(candidate)
            && candidate.Length >= 4
            && PlaylistIdCharsRegex().IsMatch(candidate)
            && SupportedPlaylistPrefixes.Any(prefix => candidate.StartsWith(prefix, StringComparison.Ordinal))
            && PlaylistId.TryParse(candidate) is { } parsed)
        {
            canonicalId = parsed.Value;
            return true;
        }

        canonicalId = string.Empty;
        return false;
    }
}
