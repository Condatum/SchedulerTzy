namespace SchedulerTzy.Web.Data.Entities;

/// <summary>
/// Bitmask representing recurring broadcast days for a television schedule slot.
/// </summary>
[Flags]
public enum DaysOfWeekMask
{
    None = 0,
    Sunday = 1,
    Monday = 2,
    Tuesday = 4,
    Wednesday = 8,
    Thursday = 16,
    Friday = 32,
    Saturday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekends = Saturday | Sunday,
    EveryDay = Weekdays | Weekends
}

public static class DaysOfWeekMaskExtensions
{
    private const int AllDaysBits = (int)DaysOfWeekMask.EveryDay;

    public static DaysOfWeekMask ToMask(this DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => DaysOfWeekMask.Sunday,
        DayOfWeek.Monday => DaysOfWeekMask.Monday,
        DayOfWeek.Tuesday => DaysOfWeekMask.Tuesday,
        DayOfWeek.Wednesday => DaysOfWeekMask.Wednesday,
        DayOfWeek.Thursday => DaysOfWeekMask.Thursday,
        DayOfWeek.Friday => DaysOfWeekMask.Friday,
        DayOfWeek.Saturday => DaysOfWeekMask.Saturday,
        _ => DaysOfWeekMask.None
    };

    public static bool Matches(this DaysOfWeekMask mask, DayOfWeek day) =>
        (mask & day.ToMask()) != DaysOfWeekMask.None;

    /// <summary>
    /// Rotates the 7-day broadcast bitmask forward (or backward) by <paramref name="dayOffset"/> days.
    /// </summary>
    public static DaysOfWeekMask ShiftDays(this DaysOfWeekMask mask, int dayOffset)
    {
        var raw = (int)mask & AllDaysBits;
        if (raw == 0 || raw == AllDaysBits)
        {
            return (DaysOfWeekMask)raw;
        }

        var shift = ((dayOffset % 7) + 7) % 7;
        if (shift == 0)
        {
            return (DaysOfWeekMask)raw;
        }

        var rotated = ((raw << shift) | (raw >> (7 - shift))) & AllDaysBits;
        return (DaysOfWeekMask)rotated;
    }

    public static string ToShortLabel(this DaysOfWeekMask mask)
    {
        if (mask == DaysOfWeekMask.EveryDay) return "Every Day";
        if (mask == DaysOfWeekMask.Weekdays) return "Mon–Fri";
        if (mask == DaysOfWeekMask.Weekends) return "Sat–Sun";
        if (mask == DaysOfWeekMask.None) return "Unscheduled";

        var names = new List<string>(7);
        if (mask.HasFlag(DaysOfWeekMask.Monday)) names.Add("Mon");
        if (mask.HasFlag(DaysOfWeekMask.Tuesday)) names.Add("Tue");
        if (mask.HasFlag(DaysOfWeekMask.Wednesday)) names.Add("Wed");
        if (mask.HasFlag(DaysOfWeekMask.Thursday)) names.Add("Thu");
        if (mask.HasFlag(DaysOfWeekMask.Friday)) names.Add("Fri");
        if (mask.HasFlag(DaysOfWeekMask.Saturday)) names.Add("Sat");
        if (mask.HasFlag(DaysOfWeekMask.Sunday)) names.Add("Sun");
        return string.Join(", ", names);
    }
}
