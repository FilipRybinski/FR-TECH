using FluentValidation;
using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Resources;

namespace Identity.Application.Validators;

/// <summary>Rules of the account settings (docs/ARCHITECTURE.md § 3.2), the same as the frontend's.</summary>
internal static class AccountSettingsRules
{
    /// <summary>Signed tickets of the sign-in steps (2FA, reactivation).</summary>
    public const int TicketMaxLength = 512;

    /// <summary>The current password of a dialog: required, as long as sign-in accepts.</summary>
    public static IRuleBuilderOptions<T, string?> CurrentPassword<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.NotEmpty().MaximumLength(AccountRules.SignInPasswordMaxLength);

    /// <summary>A code from the authenticator app: exactly 6 digits, spaces allowed.</summary>
    public static IRuleBuilderOptions<T, string> AppCode<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(code => IsAppCode(code))
            .WithErrorCode(ValidationCodes.InvalidTwoFactorCode)
            .WithMessage(_ => IdentityMessages.InvalidTwoFactorCode);

    /// <summary>An app code or a recovery code <c>xxxx-xxxx</c>.</summary>
    public static IRuleBuilderOptions<T, string> AnyTwoFactorCode<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(code => IsAppCode(code) || RecoveryCodes.IsWellFormed(code))
            .WithErrorCode(ValidationCodes.InvalidTwoFactorCode)
            .WithMessage(_ => IdentityMessages.InvalidTwoFactorCode);

    public static bool IsAppCode(string? code) =>
        code is not null && Totp.Normalize(code) is { Length: Totp.Digits } digits && digits.All(char.IsAsciiDigit);
}

internal sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(r => r.CurrentPassword).CurrentPassword();
        RuleFor(r => r.NewPassword).NewPassword()
            .Must((request, password) => password != request.CurrentPassword)
            .WithErrorCode(ValidationCodes.PasswordUnchanged)
            .WithMessage(_ => IdentityMessages.PasswordUnchanged);
    }
}

internal sealed class RequestEmailChangeRequestValidator : AbstractValidator<RequestEmailChangeRequest>
{
    public RequestEmailChangeRequestValidator()
    {
        RuleFor(r => r.NewEmail)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(AccountRules.EmailMaxLength)
            .MustBePlainEmailAddress();
        RuleFor(r => r.Password).CurrentPassword();
    }
}

internal sealed class TokenRequestValidator : AbstractValidator<TokenRequest>
{
    public TokenRequestValidator() => RuleFor(r => r.Token).NotEmpty().MaximumLength(AccountRules.TokenMaxLength);
}

internal sealed class PasswordRequestValidator : AbstractValidator<PasswordRequest>
{
    public PasswordRequestValidator() => RuleFor(r => r.Password).CurrentPassword();
}

internal sealed class CodeRequestValidator : AbstractValidator<CodeRequest>
{
    public CodeRequestValidator() => RuleFor(r => r.Code).AppCode();
}

internal sealed class DisableTwoFactorRequestValidator : AbstractValidator<DisableTwoFactorRequest>
{
    public DisableTwoFactorRequestValidator()
    {
        RuleFor(r => r.Password).CurrentPassword();
        RuleFor(r => r.Code).AnyTwoFactorCode();
    }
}

internal sealed class RegenerateRecoveryCodesRequestValidator : AbstractValidator<RegenerateRecoveryCodesRequest>
{
    public RegenerateRecoveryCodesRequestValidator()
    {
        RuleFor(r => r.Password).CurrentPassword();
        RuleFor(r => r.Code).AnyTwoFactorCode();
    }
}

internal sealed class SignInTwoFactorValidator : AbstractValidator<SignInTwoFactor>
{
    public SignInTwoFactorValidator()
    {
        RuleFor(r => r.Challenge).NotEmpty().MaximumLength(AccountSettingsRules.TicketMaxLength);
        // One of the two: a code from the app or a recovery code.
        RuleFor(r => r.Code!).AppCode().When(r => string.IsNullOrWhiteSpace(r.RecoveryCode));
        RuleFor(r => r.RecoveryCode!)
            .Must(RecoveryCodes.IsWellFormed)
            .WithErrorCode(ValidationCodes.InvalidTwoFactorCode)
            .WithMessage(_ => IdentityMessages.InvalidTwoFactorCode)
            .When(r => !string.IsNullOrWhiteSpace(r.RecoveryCode));
    }
}

internal sealed class DeactivateAccountRequestValidator : AbstractValidator<DeactivateAccountRequest>
{
    public DeactivateAccountRequestValidator() =>
        RuleFor(r => r.Password).MaximumLength(AccountRules.SignInPasswordMaxLength);
}

internal sealed class DeleteAccountRequestValidator : AbstractValidator<DeleteAccountRequest>
{
    /// <summary>The word typed to confirm (D-U8): Polish or English, any case.</summary>
    public static bool IsConfirmation(string? value) =>
        value?.Trim().ToUpperInvariant() is "USUŃ" or "DELETE";

    public DeleteAccountRequestValidator()
    {
        RuleFor(r => r.Password).MaximumLength(AccountRules.SignInPasswordMaxLength);
        RuleFor(r => r.Confirmation)
            .Must(IsConfirmation)
            .WithErrorCode(ValidationCodes.ConfirmationMismatch)
            .WithMessage(_ => IdentityMessages.ConfirmationMismatch);
    }
}

internal sealed class ReactivateAccountRequestValidator : AbstractValidator<ReactivateAccountRequest>
{
    public ReactivateAccountRequestValidator() =>
        RuleFor(r => r.Reactivation).NotEmpty().MaximumLength(AccountSettingsRules.TicketMaxLength);
}
