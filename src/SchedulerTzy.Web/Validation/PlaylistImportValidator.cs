using FluentValidation;
using SchedulerTzy.Web.Models;

namespace SchedulerTzy.Web.Validation;

/// <summary>
/// Validates YouTube playlist/video import form submissions.
/// </summary>
public sealed class PlaylistImportValidator : AbstractValidator<PlaylistImportFormModel>
{
    public PlaylistImportValidator()
    {
        RuleFor(x => x.UrlOrId)
            .NotEmpty()
            .WithMessage("Enter a YouTube playlist URL, video URL, or ID.");
    }
}
