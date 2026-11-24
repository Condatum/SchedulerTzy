using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Data.Queries;

/// <summary>
/// Fast read-only Dapper query contract for the multi-channel Electronic Program Guide (EPG).
/// </summary>
public interface ITvGuideReadRepository
{
    Task<IReadOnlyList<EpgChannelRow>> GetPublicGuideAsync(DaysOfWeekMask dayFilter, CancellationToken ct = default);
}
