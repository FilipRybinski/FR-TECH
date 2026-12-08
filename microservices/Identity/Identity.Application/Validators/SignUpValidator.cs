using FluentValidation.Results;
using Identity.Core.Resources;
using FluentValidation;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;

namespace Identity.Application.Validators;

internal sealed class SignUpValidator : AbstractValidator<Queries.SignUp.SignUp>
{
    public SignUpValidator(IUserIdentityRepository userIdentityRepository)
    {
        RuleFor(p => p.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(AccountRules.EmailMaxLength)
            .EmailAddress()
            .Custom((value, context) =>
            {
                if (userIdentityRepository.IsEmailAlreadyExists(_Identity.NormalizeEmail(value)))
                {
                    context.AddFailure(new ValidationFailure(context.PropertyPath, IdentityMessages.EmailTaken) { ErrorCode = ValidationCodes.EmailTaken });
                }
            });
        // BACKEND-FR-TECH § 2.1: the same rules as the registration form (and the profile form, D-U2).
        RuleFor(p => p.Name).PersonName();
        RuleFor(p => p.Surname).PersonName();
        RuleFor(p => p.Password).NewPassword();
        RuleFor(p => p.AcceptTerms)
            .Equal(true)
            .WithErrorCode(ValidationCodes.TermsNotAccepted)
            .WithMessage(_ => IdentityMessages.TermsNotAccepted);
        RuleFor(p => p.Language)
            .Must(value => PreferenceValues.TryParseLanguage(value, out _))
            .When(p => p.Language is not null)
            .WithErrorCode(ValidationCodes.InvalidLanguage)
            .WithMessage(_ => string.Format(IdentityMessages.InvalidLanguage, string.Join(", ", PreferenceValues.Languages)));
    }
}
