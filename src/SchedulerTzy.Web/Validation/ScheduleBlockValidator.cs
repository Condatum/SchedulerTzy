using System.Globalization;
using FluentValidation;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Validation;

/// <summary>
/// Validates sequential playlist block scheduling parameters.
/// </summary>
public sealed class ScheduleBlockValidator : AbstractValidator<ScheduleBlockFormModel>
{
    private static readonly string[] StartTimeFormats = ["HH:mm", "HH:mm:ss"];

    public ScheduleBlockValidator()
    {
        RuleFor(x => x.StartTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Start time is required.")
            .Must(time => TryParseStartTime(time, out _))
            .WithMessage("Start time must be in HH:mm or HH:mm:ss format.");

        RuleFor(x => x.DaysOfWeekMask)
            .Cascade(CascadeMode.Stop)
            .NotEqual(DaysOfWeekMask.None)
            .WithMessage("Select at least one broadcast day.")
            .Must(BeValidDaysMask)
            .WithMessage("Invalid broadcast days selection.");
    }

    internal static bool TryParseStartTime(string? value, out TimeOnly parsedTime)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsedTime = default;
            return false;
        }

        return TimeOnly.TryParseExact(
            value.Trim(),
            StartTimeFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out parsedTime);
    }

    internal static bool BeValidDaysMask(DaysOfWeekMask mask) =>
        (mask & ~DaysOfWeekMask.EveryDay) == DaysOfWeekMask.None;
}
