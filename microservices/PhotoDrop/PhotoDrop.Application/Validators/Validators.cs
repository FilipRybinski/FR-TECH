using FluentValidation;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Resources;

namespace PhotoDrop.Application.Validators;

/// <summary>Codes of PhotoDrop's own validation errors (<c>errors.{field}[].code</c>), stable for the frontend.</summary>
public static class ValidationCodes
{
    public const string InvalidValue = "InvalidValue";
    public const string InvalidPin = "INVALID_PIN_FORMAT";
}

/// <summary>Same limits as the wizard form (§ 3.3), for create and update.</summary>
internal sealed class EventDetailsRules : AbstractValidator<IEventDetailsRequest>
{
    public EventDetailsRules()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(PhotoEvent.NameMaxLength);
        RuleFor(r => r.OrganizerLabel).MaximumLength(PhotoEvent.OrganizerLabelMaxLength);
        RuleFor(r => r.Greeting).MaximumLength(PhotoEvent.GreetingMaxLength);
        RuleFor(r => r.Rules).NotNull().SetValidator(new EventRulesRequestValidator());
    }
}

internal sealed class EventRulesRequestValidator : AbstractValidator<EventRulesRequest>
{
    public EventRulesRequestValidator()
    {
        RuleFor(r => r.GuestNameMode)
            .Must(v => EnumValues.TryParseGuestNameMode(v, out _))
            .WithErrorCode(ValidationCodes.InvalidValue)
            .WithMessage(_ => PhotoDropMessages.InvalidValue);
        RuleFor(r => r.PerDeviceLimit).InclusiveBetween(1, 10_000).When(r => r.PerDeviceLimit is not null);
        RuleFor(r => r.Pin)
            .Matches("^[0-9]{4,6}$")
            .When(r => !string.IsNullOrEmpty(r.Pin))
            .WithErrorCode(ValidationCodes.InvalidPin)
            .WithMessage(_ => PhotoDropMessages.InvalidPinFormat);
    }
}

internal sealed class CreatePhotoEventRequestValidator : AbstractValidator<CreatePhotoEventRequest>
{
    public CreatePhotoEventRequestValidator()
    {
        Include(new EventDetailsRules());
        RuleFor(r => r.PendingConnectionId).NotEmpty();
    }
}

internal sealed class UpdatePhotoEventRequestValidator : AbstractValidator<UpdatePhotoEventRequest>
{
    public UpdatePhotoEventRequestValidator()
    {
        Include(new EventDetailsRules());
    }
}

internal sealed class DeleteUploadsRequestValidator : AbstractValidator<DeleteUploadsRequest>
{
    public DeleteUploadsRequestValidator()
    {
        RuleFor(r => r.Ids)
            .Must(ids => ids is { Count: >= 1 and <= DeleteUploadsHandler.MaxIds } && ids.Distinct().Count() == ids.Count
                         && ids.All(id => id != Guid.Empty))
            .WithErrorCode(ValidationCodes.InvalidValue)
            .WithMessage(_ => PhotoDropMessages.InvalidUploadSelection);
    }
}

internal sealed class ReopenEventRequestValidator : AbstractValidator<ReopenEventRequest>
{
    public ReopenEventRequestValidator()
    {
        RuleFor(r => r.PendingConnectionId).NotEmpty();
    }
}

internal sealed class ChooseFolderRequestValidator : AbstractValidator<ChooseFolderRequest>
{
    public ChooseFolderRequestValidator()
    {
        RuleFor(r => r.Mode)
            .Must(m => m is FolderModes.New or FolderModes.Existing)
            .WithErrorCode(ValidationCodes.InvalidValue)
            .WithMessage(_ => PhotoDropMessages.InvalidValue);
        RuleFor(r => r.FolderId).NotEmpty().When(r => r.Mode == FolderModes.Existing);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(PhotoEvent.NameMaxLength)
            // A folder name cannot carry path separators or characters the clouds refuse.
            .Must(n => n is null || n.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0)
            .WithErrorCode(ValidationCodes.InvalidValue)
            .WithMessage(_ => PhotoDropMessages.InvalidFolderName);
    }
}

internal sealed class VerifyPinRequestValidator : AbstractValidator<VerifyPinRequest>
{
    public VerifyPinRequestValidator()
    {
        RuleFor(r => r.Pin).NotEmpty().MaximumLength(6);
        RuleFor(r => r.DeviceId).NotEmpty();
    }
}

internal sealed class BeginUploadRequestValidator : AbstractValidator<BeginUploadRequest>
{
    public BeginUploadRequestValidator()
    {
        RuleFor(r => r.FileName).NotEmpty().MaximumLength(1024);
        RuleFor(r => r.MimeType).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Size).GreaterThan(0).WithErrorCode(ValidationCodes.InvalidValue).WithMessage(_ => PhotoDropMessages.InvalidValue);
        RuleFor(r => r.DeviceId).NotEmpty();
        RuleFor(r => r.GuestName).MaximumLength(Upload.GuestNameMaxLength);
        RuleFor(r => r.PinToken).MaximumLength(300);
    }
}

internal sealed class DeviceRequestValidator : AbstractValidator<DeviceRequest>
{
    public DeviceRequestValidator()
    {
        RuleFor(r => r.DeviceId).NotEmpty();
    }
}
