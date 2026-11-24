using System.Text.RegularExpressions;
using FluentValidation;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Validation;

/// <summary>
/// Validates channel creation and edit form inputs.
/// </summary>
public sealed partial class ChannelFormValidator : AbstractValidator<ChannelFormModel>
{
    public ChannelFormValidator()
    {
        RuleFor(x => x.ChannelNumber)
            .InclusiveBetween(1, 9999)
            .WithMessage("Channel number must be between 1 and 9999.");

        RuleFor(x => x.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Channel name is required.")
            .Length(2, 80)
            .WithMessage("Channel name must be between 2 and 80 characters.")
            .Must(name => name.Trim().Length >= 2)
            .WithMessage("Channel name must contain at least 2 non-whitespace characters.");

        RuleFor(x => x.Slug)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Channel slug is required.")
            .Length(2, 80)
            .WithMessage("Channel slug must be between 2 and 80 characters.")
            .Matches(SlugPattern())
            .WithMessage("Channel slug must use lowercase letters, digits, and single hyphens only.");

        RuleFor(x => x.TimeZoneId)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Time zone is required.")
            .Must(BeValidTimeZone)
            .WithMessage("Please select a valid system or IANA time zone.");
    }

    private static bool BeValidTimeZone(string? timeZoneId) =>
        !string.IsNullOrWhiteSpace(timeZoneId) &&
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _);

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
