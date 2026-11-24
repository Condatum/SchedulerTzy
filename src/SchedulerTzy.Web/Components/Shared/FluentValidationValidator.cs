using System.Globalization;
using FluentValidation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace SchedulerTzy.Web.Components.Shared;

/// <summary>
/// Bridges Blazor's <see cref="EditContext"/> validation lifecycle with FluentValidation <see cref="IValidator"/>s from DI.
/// </summary>
public sealed class FluentValidationValidator : ComponentBase, IDisposable
{
    private static readonly char[] PropertySeparators = ['.', '['];

    private EditContext? _attachedEditContext;
    private ValidationMessageStore? _validationMessageStore;

    [CascadingParameter]
    public EditContext? CurrentEditContext { get; set; }

    [Parameter]
    public IValidator? Validator { get; set; }

    [Inject]
    public IServiceProvider ServiceProvider { get; set; } = default!;

    protected override void OnInitialized()
    {
        if (CurrentEditContext is null)
        {
            throw new InvalidOperationException(
                $"{nameof(FluentValidationValidator)} requires a cascading parameter of type {nameof(EditContext)}. " +
                $"For example, you can use {nameof(FluentValidationValidator)} inside an {nameof(EditForm)}.");
        }

        AttachEditContext(CurrentEditContext);
    }

    protected override void OnParametersSet()
    {
        if (CurrentEditContext is not null && !ReferenceEquals(CurrentEditContext, _attachedEditContext))
        {
            DetachEditContext();
            AttachEditContext(CurrentEditContext);
        }
    }

    public void Dispose()
    {
        DetachEditContext();
    }

    private void AttachEditContext(EditContext editContext)
    {
        _attachedEditContext = editContext;
        _validationMessageStore = new ValidationMessageStore(editContext);
        _attachedEditContext.OnValidationRequested += HandleValidationRequested;
        _attachedEditContext.OnFieldChanged += HandleFieldChanged;
    }

    private void DetachEditContext()
    {
        if (_attachedEditContext is null)
        {
            return;
        }

        _attachedEditContext.OnValidationRequested -= HandleValidationRequested;
        _attachedEditContext.OnFieldChanged -= HandleFieldChanged;
        _validationMessageStore?.Clear();
        _validationMessageStore = null;
        _attachedEditContext = null;
    }

    private void HandleValidationRequested(object? sender, ValidationRequestedEventArgs args)
    {
        if (_attachedEditContext is null || _validationMessageStore is null)
        {
            return;
        }

        _validationMessageStore.Clear();

        var validator = ResolveValidator(_attachedEditContext.Model);
        if (validator is null)
        {
            _attachedEditContext.NotifyValidationStateChanged();
            return;
        }

        var context = new ValidationContext<object>(_attachedEditContext.Model);
        var result = validator.Validate(context);

        foreach (var failure in result.Errors)
        {
            var fieldIdentifier = ToFieldIdentifier(_attachedEditContext, failure.PropertyName);
            _validationMessageStore.Add(fieldIdentifier, failure.ErrorMessage);
        }

        _attachedEditContext.NotifyValidationStateChanged();
    }

    private void HandleFieldChanged(object? sender, FieldChangedEventArgs args)
    {
        if (_attachedEditContext is null || _validationMessageStore is null)
        {
            return;
        }

        _validationMessageStore.Clear(args.FieldIdentifier);

        var validator = ResolveValidator(_attachedEditContext.Model);
        if (validator is null)
        {
            _attachedEditContext.NotifyValidationStateChanged();
            return;
        }

        var context = ReferenceEquals(args.FieldIdentifier.Model, _attachedEditContext.Model) &&
                      !string.IsNullOrEmpty(args.FieldIdentifier.FieldName)
            ? ValidationContext<object>.CreateWithOptions(
                _attachedEditContext.Model,
                strategy => strategy.IncludeProperties(args.FieldIdentifier.FieldName))
            : new ValidationContext<object>(_attachedEditContext.Model);

        var result = validator.Validate(context);

        foreach (var failure in result.Errors)
        {
            var fieldIdentifier = ToFieldIdentifier(_attachedEditContext, failure.PropertyName);
            if (fieldIdentifier.Equals(args.FieldIdentifier))
            {
                _validationMessageStore.Add(fieldIdentifier, failure.ErrorMessage);
            }
        }

        _attachedEditContext.NotifyValidationStateChanged();
    }

    private IValidator? ResolveValidator(object model)
    {
        if (Validator is not null)
        {
            return Validator;
        }

        var validatorType = typeof(IValidator<>).MakeGenericType(model.GetType());
        return ServiceProvider?.GetService(validatorType) as IValidator;
    }

    private static FieldIdentifier ToFieldIdentifier(EditContext editContext, string? propertyPath)
    {
        if (string.IsNullOrEmpty(propertyPath))
        {
            return new FieldIdentifier(editContext.Model, string.Empty);
        }

        object currentObj = editContext.Model;
        var span = propertyPath.AsSpan();

        while (true)
        {
            var separatorIndex = span.IndexOfAny(PropertySeparators);
            if (separatorIndex < 0)
            {
                return new FieldIdentifier(currentObj, span.ToString());
            }

            var segment = span[..separatorIndex].ToString();
            span = span[(separatorIndex + 1)..];

            object? nextObj;
            if (segment.EndsWith(']'))
            {
                // Indexed element in collection path (e.g., Items[0].Name)
                segment = segment[..^1];
                var prop = currentObj.GetType().GetProperty("Item");
                if (prop is null)
                {
                    return new FieldIdentifier(editContext.Model, propertyPath);
                }

                var indexerType = prop.GetIndexParameters()[0].ParameterType;
                var indexerValue = Convert.ChangeType(segment, indexerType, CultureInfo.InvariantCulture);
                nextObj = prop.GetValue(currentObj, [indexerValue]);
            }
            else
            {
                var prop = currentObj.GetType().GetProperty(segment);
                if (prop is null)
                {
                    return new FieldIdentifier(editContext.Model, propertyPath);
                }

                nextObj = prop.GetValue(currentObj);
            }

            if (nextObj is null)
            {
                return new FieldIdentifier(currentObj, segment);
            }

            currentObj = nextObj;

            if (span.Length > 0 && span[0] == '.')
            {
                span = span[1..];
            }
        }
    }
}
