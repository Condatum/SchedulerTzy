using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Services.Abstractions;

/// <summary>
/// Extracts playlist and video metadata (titles, thumbnails, exact durations) from YouTube without an API key.
/// </summary>
public interface IYouTubeImportService
{
    Task<PlaylistImportResult> ImportFromUrlAsync(string urlOrId, CancellationToken cancellationToken = default);
}
