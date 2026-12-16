using FluentValidation;
using Identity.Application.Account;

namespace Identity.Application.Validators;

internal sealed class RequestTwoFactorDisableLinkValidator : AbstractValidator<RequestTwoFactorDisableLink>
{
    public RequestTwoFactorDisableLinkValidator() =>
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength).MustBePlainEmailAddress();
}

internal sealed class StartTwoFactorDisableValidator : AbstractValidator<StartTwoFactorDisable>
{
    public StartTwoFactorDisableValidator()
    {
        RuleFor(p => p.Token).NotEmpty().MaximumLength(AccountRules.TokenMaxLength);
        RuleFor(p => p.Password!).MaximumLength(AccountRules.SignInPasswordMaxLength).When(p => p.Password is not null);
    }
}
