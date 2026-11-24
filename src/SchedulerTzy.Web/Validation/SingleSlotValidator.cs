using FluentValidation;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Validation;

/// <summary>
/// Validates single broadcast slot creation parameters.
/// </summary>
public sealed class SingleSlotValidator : AbstractValidator<SingleSlotFormModel>
{
    public SingleSlotValidator()
    {
        RuleFor(x => x.VideoItemId)
            .NotEqual(Guid.Empty)
            .WithMessage("Please select a video.");

        RuleFor(x => x.StartTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Start time is required.")
            .Must(time => ScheduleBlockValidator.TryParseStartTime(time, out _))
            .WithMessage("Start time must be in HH:mm or HH:mm:ss format.");

        RuleFor(x => x.DurationSeconds)
            .InclusiveBetween(5, 43_200)
            .WithMessage("Slot duration must be between 5 seconds and 12 hours (43,200 seconds).");

        RuleFor(x => x.DaysOfWeekMask)
            .Cascade(CascadeMode.Stop)
            .NotEqual(DaysOfWeekMask.None)
            .WithMessage("Select at least one broadcast day.")
            .Must(ScheduleBlockValidator.BeValidDaysMask)
            .WithMessage("Invalid broadcast days selection.");
    }
}
