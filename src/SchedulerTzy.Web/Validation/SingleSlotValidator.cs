using System.Globalization;
using FluentValidation;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Validation;

/// <summary>
/// Validates single-slot manual schedule additions and precision overrides.
/// </summary>
public sealed class SingleSlotValidator : AbstractValidator<SingleSlotFormModel>
{
    public SingleSlotValidator()
    {
        RuleFor(x => x.VideoItemId)
            .NotEqual(Guid.Empty)
            .WithMessage("Select an imported video to schedule.");

        RuleFor(x => x.StartTime)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Start time is required.")
            .Must(time => ScheduleBlockValidator.TryParseStartTime(time, out _))
            .WithMessage("Start time must be in HH:mm or HH:mm:ss format.");

        RuleFor(x => x.DurationSeconds)
            .InclusiveBetween(1, 86_400)
            .WithMessage("Duration must be between 1 second and 24 hours.");

        RuleFor(x => x.DaysOfWeekMask)
            .Cascade(CascadeMode.Stop)
            .NotEqual(DaysOfWeekMask.None)
            .WithMessage("Select at least one broadcast day.")
            .Must(ScheduleBlockValidator.BeValidDaysMask)
            .WithMessage("Invalid broadcast days selection.");

        RuleFor(x => x.CustomTitle)
            .MaximumLength(200)
            .WithMessage("Custom title cannot exceed 200 characters.");
    }
}
