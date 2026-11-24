using Dapper;
using Npgsql;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Data.Queries;

/// <summary>
/// Dapper-backed read repository for fast multi-channel public Electronic Program Guide queries.
/// </summary>
public sealed class TvGuideReadRepository(NpgsqlDataSource dataSource) : ITvGuideReadRepository
{
    private const string PublicChannelsSql = """
        SELECT
            "Id" AS "ChannelId",
            "ChannelNumber",
            "Name",
            "Slug",
            "Category",
            "TimeZoneId"
        FROM "Channels"
        WHERE "IsPublic" = TRUE
        ORDER BY "ChannelNumber";
        """;

    private const string PublicSlotsByDayMaskSql = """
        SELECT
            s."Id" AS "SlotId",
            s."ChannelId",
            v."YouTubeVideoId",
            COALESCE(NULLIF(s."CustomTitle", ''), v."Title") AS "Title",
            v."ThumbnailUrl",
            s."DaysOfWeekMask",
            s."StartSecondOfDay",
            s."DurationSeconds"
        FROM "ScheduleSlots" s
        INNER JOIN "Channels" c ON c."Id" = s."ChannelId"
        INNER JOIN "VideoItems" v ON v."Id" = s."VideoItemId"
        WHERE c."IsPublic" = TRUE
          AND (s."DaysOfWeekMask" & @DayMask) != 0
        ORDER BY s."StartSecondOfDay", s."SortOrder";
        """;

    public async Task<IReadOnlyList<EpgChannelRow>> GetPublicGuideAsync(
        DaysOfWeekMask dayFilter,
        CancellationToken ct = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);

        var channels = (await conn.QueryAsync<ChannelQueryRow>(
            new CommandDefinition(PublicChannelsSql, cancellationToken: ct))).ToList();

        if (channels.Count == 0)
        {
            return Array.Empty<EpgChannelRow>();
        }

        // Include yesterday and tomorrow so cross-midnight spillover and timezone-shifted channels project cleanly.
        var expandedMask = dayFilter | dayFilter.ShiftDays(-1) | dayFilter.ShiftDays(1);

        var slotRows = await conn.QueryAsync<SlotQueryRow>(
            new CommandDefinition(
                PublicSlotsByDayMaskSql,
                new { DayMask = (int)expandedMask },
                cancellationToken: ct));

        var slotsByChannel = new Dictionary<Guid, List<EpgSlotDto>>(channels.Count);
        foreach (var row in slotRows)
        {
            if (!slotsByChannel.TryGetValue(row.ChannelId, out var list))
            {
                list = [];
                slotsByChannel[row.ChannelId] = list;
            }

            list.Add(new EpgSlotDto(
                row.SlotId,
                row.ChannelId,
                row.YouTubeVideoId,
                row.Title,
                row.ThumbnailUrl,
                (DaysOfWeekMask)row.DaysOfWeekMask,
                row.StartSecondOfDay,
                row.DurationSeconds));
        }

        var result = new List<EpgChannelRow>(channels.Count);
        foreach (var channel in channels)
        {
            IReadOnlyList<EpgSlotDto> channelSlots = slotsByChannel.TryGetValue(channel.ChannelId, out var found)
                ? found
                : Array.Empty<EpgSlotDto>();

            result.Add(new EpgChannelRow(
                channel.ChannelId,
                channel.ChannelNumber,
                channel.Name,
                channel.Slug,
                channel.Category,
                channel.TimeZoneId,
                channelSlots));
        }

        return result;
    }

    private sealed class ChannelQueryRow
    {
        public Guid ChannelId { get; init; }
        public int ChannelNumber { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Slug { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string TimeZoneId { get; init; } = string.Empty;
    }

    private sealed class SlotQueryRow
    {
        public Guid SlotId { get; init; }
        public Guid ChannelId { get; init; }
        public string YouTubeVideoId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string ThumbnailUrl { get; init; } = string.Empty;
        public int DaysOfWeekMask { get; init; }
        public int StartSecondOfDay { get; init; }
        public int DurationSeconds { get; init; }
    }
}
