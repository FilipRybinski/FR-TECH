using FluentValidation;
using Identity.Application.Account;

namespace Identity.Application.Validators;

// Only the sizes: a wrong format is a wrong answer that counts on the limit, like any other guess.
internal sealed class ReauthPasswordRequestValidator : AbstractValidator<ReauthPasswordRequest>
{
    public ReauthPasswordRequestValidator() => RuleFor(r => r.Password).MaximumLength(AccountRules.SignInPasswordMaxLength);
}

internal sealed class ReauthCodeRequestValidator : AbstractValidator<ReauthCodeRequest>
{
    public ReauthCodeRequestValidator() => RuleFor(r => r.Code).MaximumLength(32);
}

internal sealed class ReauthTwoFactorRequestValidator : AbstractValidator<ReauthTwoFactorRequest>
{
    public ReauthTwoFactorRequestValidator()
    {
        RuleFor(r => r.Code).MaximumLength(32);
        RuleFor(r => r.RecoveryCode).MaximumLength(32);
    }
}
