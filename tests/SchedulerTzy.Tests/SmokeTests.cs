using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Tests;

public class SmokeTests
{
    [Fact]
    public void DaysOfWeekMask_EveryDay_MatchesAllWeekdays()
    {
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            Assert.True(DaysOfWeekMask.EveryDay.Matches(day));
        }
    }
}
