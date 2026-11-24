using FluentValidation;
using FluentValidation.TestHelper;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SchedulerTzy.Web.Components.Shared;
using SchedulerTzy.Web.Data.Entities;
using SchedulerTzy.Web.Models;
using SchedulerTzy.Web.Validation;

namespace SchedulerTzy.Tests;

public class ValidatorsTests
{
    private readonly ChannelFormValidator _channelValidator = new();
    private readonly PlaylistImportValidator _playlistValidator = new();
    private readonly ScheduleBlockValidator _blockValidator = new();
    private readonly SingleSlotValidator _slotValidator = new();

    private static ChannelFormModel CreateValidChannelModel() => new()
    {
        ChannelNumber = 103,
        Name = "Late Night Arcade",
        Slug = "late-night-arcade",
        Description = "Classic game soundtracks and speedruns.",
        Category = "Gaming",
        TimeZoneId = "Asia/Manila",
        IsPublic = true
    };

    [Theory]
    [InlineData(1)]
    [InlineData(103)]
    [InlineData(9999)]
    public void ChannelFormValidator_ValidChannelNumber_Passes(int channelNumber)
    {
        var model = CreateValidChannelModel();
        model.ChannelNumber = channelNumber;

        var result = _channelValidator.TestValidate(model);

        result.ShouldNotHaveValidationErrorFor(x => x.ChannelNumber);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10_000)]
    public void ChannelFormValidator_InvalidChannelNumber_Fails(int channelNumber)
    {
        var model = CreateValidChannelModel();
        model.ChannelNumber = channelNumber;

        var result = _channelValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.ChannelNumber);
    }

    [Theory]
    [InlineData("TV")]
    [InlineData("Retro Synth Radio")]
    public void ChannelFormValidator_ValidName_Passes(string name)
    {
        var model = CreateValidChannelModel();
        model.Name = name;

        var result = _channelValidator.TestValidate(model);

        result.ShouldNotHaveValidationErrorFor(x => x.Name);
    }

    [Fact]
    public void ChannelFormValidator_MaxLengthName_PassesAndOver80Fails()
    {
        var valid = CreateValidChannelModel();
        valid.Name = new string('A', 80);
        _channelValidator.TestValidate(valid).ShouldNotHaveValidationErrorFor(x => x.Name);

        var tooLong = CreateValidChannelModel();
        tooLong.Name = new string('A', 81);
        _channelValidator.TestValidate(tooLong).ShouldHaveValidationErrorFor(x => x.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData(" A ")]
    public void ChannelFormValidator_InvalidName_Fails(string name)
    {
        var model = CreateValidChannelModel();
        model.Name = name;

        var result = _channelValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.Name);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("ch1")]
    [InlineData("sci-fi-24")]
    public void ChannelFormValidator_ValidSlug_Passes(string slug)
    {
        var model = CreateValidChannelModel();
        model.Slug = slug;

        var result = _channelValidator.TestValidate(model);

        result.ShouldNotHaveValidationErrorFor(x => x.Slug);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("My-Channel")]
    [InlineData("my_channel")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("double--hyphen")]
    [InlineData("has space")]
    public void ChannelFormValidator_InvalidSlug_Fails(string slug)
    {
        var model = CreateValidChannelModel();
        model.Slug = slug;

        var result = _channelValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.Slug);
    }

    [Fact]
    public void ChannelFormValidator_SlugOver80Chars_Fails()
    {
        var valid = CreateValidChannelModel();
        valid.Slug = new string('a', 80);
        _channelValidator.TestValidate(valid).ShouldNotHaveValidationErrorFor(x => x.Slug);

        var invalid = CreateValidChannelModel();
        invalid.Slug = new string('a', 81);
        _channelValidator.TestValidate(invalid).ShouldHaveValidationErrorFor(x => x.Slug);
    }

    [Theory]
    [InlineData("UTC")]
    [InlineData("Asia/Manila")]
    [InlineData("America/New_York")]
    public void ChannelFormValidator_ValidTimeZone_Passes(string timeZoneId)
    {
        var model = CreateValidChannelModel();
        model.TimeZoneId = timeZoneId;

        var result = _channelValidator.TestValidate(model);

        result.ShouldNotHaveValidationErrorFor(x => x.TimeZoneId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Invalid/Olympus_Mons")]
    public void ChannelFormValidator_InvalidTimeZone_Fails(string timeZoneId)
    {
        var model = CreateValidChannelModel();
        model.TimeZoneId = timeZoneId;

        var result = _channelValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.TimeZoneId);
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PL1234567890")]
    [InlineData("PL1234567890")]
    [InlineData("dQw4w9WgXcQ")]
    public void PlaylistImportValidator_NonEmptyUrlOrId_Passes(string urlOrId)
    {
        var result = _playlistValidator.TestValidate(new PlaylistImportFormModel { UrlOrId = urlOrId });

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void PlaylistImportValidator_EmptyOrWhitespace_Fails(string urlOrId)
    {
        var result = _playlistValidator.TestValidate(new PlaylistImportFormModel { UrlOrId = urlOrId });

        result.ShouldHaveValidationErrorFor(x => x.UrlOrId);
    }

    [Theory]
    [InlineData("00:00")]
    [InlineData("18:00")]
    [InlineData("23:59")]
    [InlineData("00:00:00")]
    [InlineData("20:00:00")]
    [InlineData("23:59:59")]
    public void ScheduleBlockValidator_ValidStartTime_Passes(string startTime)
    {
        var model = new ScheduleBlockFormModel
        {
            StartTime = startTime,
            DaysOfWeekMask = DaysOfWeekMask.Weekdays
        };

        var result = _blockValidator.TestValidate(model);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("")]
    [InlineData("9:00")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("12:00:60")]
    [InlineData("invalid")]
    public void ScheduleBlockValidator_InvalidStartTime_Fails(string startTime)
    {
        var model = new ScheduleBlockFormModel
        {
            StartTime = startTime,
            DaysOfWeekMask = DaysOfWeekMask.EveryDay
        };

        var result = _blockValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.StartTime);
    }

    [Fact]
    public void ScheduleBlockValidator_NoneDaysMask_Fails()
    {
        var model = new ScheduleBlockFormModel
        {
            StartTime = "18:00",
            DaysOfWeekMask = DaysOfWeekMask.None
        };

        var result = _blockValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.DaysOfWeekMask);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(1800)]
    [InlineData(86_400)]
    public void SingleSlotValidator_ValidModel_Passes(int durationSeconds)
    {
        var model = new SingleSlotFormModel
        {
            VideoItemId = Guid.NewGuid(),
            StartTime = "20:00:00",
            DurationSeconds = durationSeconds,
            DaysOfWeekMask = DaysOfWeekMask.Monday | DaysOfWeekMask.Wednesday
        };

        var result = _slotValidator.TestValidate(model);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void SingleSlotValidator_InvalidFields_Fail()
    {
        var model = new SingleSlotFormModel
        {
            VideoItemId = Guid.Empty,
            StartTime = "25:00",
            DurationSeconds = 0,
            DaysOfWeekMask = DaysOfWeekMask.None
        };

        var result = _slotValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.VideoItemId);
        result.ShouldHaveValidationErrorFor(x => x.StartTime);
        result.ShouldHaveValidationErrorFor(x => x.DurationSeconds);
        result.ShouldHaveValidationErrorFor(x => x.DaysOfWeekMask);
    }

    [Fact]
    public void SingleSlotValidator_DurationOver24Hours_Fails()
    {
        var model = new SingleSlotFormModel
        {
            VideoItemId = Guid.NewGuid(),
            StartTime = "10:00",
            DurationSeconds = 86_401,
            DaysOfWeekMask = DaysOfWeekMask.EveryDay
        };

        var result = _slotValidator.TestValidate(model);

        result.ShouldHaveValidationErrorFor(x => x.DurationSeconds);
    }

    [Fact]
    public async Task FluentValidationValidator_ThrowsWhenMissingEditContext()
    {
        var services = new ServiceCollection()
            .AddValidatorsFromAssemblyContaining<ChannelFormValidator>()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            renderer.Dispatcher.InvokeAsync(() =>
                renderer.RenderComponentAsync<FluentValidationValidator>(ParameterView.Empty)));
    }

    [Fact]
    public async Task FluentValidationValidator_IntegratesWithEditContextAndDiValidators()
    {
        var services = new ServiceCollection()
            .AddValidatorsFromAssemblyContaining<ChannelFormValidator>()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

        var model = new ChannelFormModel
        {
            ChannelNumber = 0,
            Name = "",
            Slug = "BAD SLUG",
            TimeZoneId = "Bad/Zone"
        };
        var editContext = new EditContext(model);

        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(CascadingEditContextHost.EditContext)] = editContext
        });

        await renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<CascadingEditContextHost>(parameters));

        // OnFieldChanged should validate only the changed field without polluting untouched fields.
        model.ChannelNumber = -1;
        editContext.NotifyFieldChanged(editContext.Field(nameof(ChannelFormModel.ChannelNumber)));
        Assert.NotEmpty(editContext.GetValidationMessages(editContext.Field(nameof(ChannelFormModel.ChannelNumber))));
        Assert.Empty(editContext.GetValidationMessages(editContext.Field(nameof(ChannelFormModel.Slug))));

        // Full EditContext.Validate() triggers OnValidationRequested across all properties.
        Assert.False(editContext.Validate());
        Assert.NotEmpty(editContext.GetValidationMessages(editContext.Field(nameof(ChannelFormModel.Name))));
        Assert.NotEmpty(editContext.GetValidationMessages(editContext.Field(nameof(ChannelFormModel.Slug))));
        Assert.NotEmpty(editContext.GetValidationMessages(editContext.Field(nameof(ChannelFormModel.TimeZoneId))));

        // Fixing values and re-validating clears errors.
        model.ChannelNumber = 105;
        model.Name = "Synthwave FM";
        model.Slug = "synthwave-fm";
        model.TimeZoneId = "UTC";

        Assert.True(editContext.Validate());
        Assert.Empty(editContext.GetValidationMessages());
    }

    private sealed class CascadingEditContextHost : ComponentBase
    {
        [Parameter]
        public EditContext EditContext { get; set; } = default!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, nameof(CascadingValue<EditContext>.Value), EditContext);
            builder.AddComponentParameter(2, nameof(CascadingValue<EditContext>.ChildContent), (RenderFragment)(childBuilder =>
            {
                childBuilder.OpenComponent<FluentValidationValidator>(0);
                childBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
