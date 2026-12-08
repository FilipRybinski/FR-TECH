using FluentValidation;
using Identity.Application.Commands.ConfirmEmail;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.ResendConfirmationEmail;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Commands.Unsubscribe;
using Identity.Core.Resources;

namespace Identity.Application.Validators;

internal static class AccountRules
{
    public const int EmailMaxLength = 254;
    public const int PasswordMinLength = 8;

    /// <summary>Upper limit of a new password (the form has the same); hashing an unbounded string costs CPU.</summary>
    public const int PasswordMaxLength = 128;

    /// <summary>Sign-in accepts longer input, so an account made before <see cref="PasswordMaxLength"/> existed still works.</summary>
    public const int SignInPasswordMaxLength = 1024;
    public const int TokenMaxLength = 128;

    /// <summary>First name and surname (sign-up form, D-U2).</summary>
    public const int NameMaxLength = 50;

    /// <summary>A password the user sets (sign-up, reset): 8–128 characters and one digit (BACKEND-FR-TECH § 2.1).</summary>
    public static IRuleBuilderOptions<T, string> NewPassword<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MinimumLength(PasswordMinLength)
            .MaximumLength(PasswordMaxLength)
            .Must(value => value.Any(char.IsAsciiDigit))
            .WithErrorCode(ValidationCodes.PasswordNeedsDigit)
            .WithMessage(_ => IdentityMessages.PasswordNeedsDigit);

    /// <summary>
    /// A first name or surname: not blank (NotEmpty rejects whitespace only; the entity trims), at most
    /// <see cref="NameMaxLength"/>, and no control characters (a tab or new line would break e-mails and the CSV export).
    /// </summary>
    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(NameMaxLength)
            .Must(value => !value.Any(char.IsControl))
            .WithErrorCode(ValidationCodes.InvalidCharacters)
            .WithMessage(_ => IdentityMessages.InvalidCharacters);
}

internal sealed class ConfirmEmailValidator : AbstractValidator<ConfirmEmail>
{
    public ConfirmEmailValidator() =>
        RuleFor(p => p.Token).NotEmpty().MaximumLength(AccountRules.TokenMaxLength);
}

internal sealed class ResendConfirmationEmailValidator : AbstractValidator<ResendConfirmationEmail>
{
    public ResendConfirmationEmailValidator() =>
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength).EmailAddress();
}

internal sealed class ForgotPasswordValidator : AbstractValidator<ForgotPassword>
{
    public ForgotPasswordValidator() =>
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength).EmailAddress();
}

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPassword>
{
    public ResetPasswordValidator()
    {
        RuleFor(p => p.Token).NotEmpty().MaximumLength(AccountRules.TokenMaxLength);
        RuleFor(p => p.Password).NewPassword();
    }
}

internal sealed class UnsubscribeValidator : AbstractValidator<Unsubscribe>
{
    public UnsubscribeValidator() =>
        RuleFor(p => p.Token).NotEmpty().MaximumLength(AccountRules.TokenMaxLength);
}
