using FluentValidation;
using Identity.Application.Queries.SignUp;
using Identity.Core.Preferences;
using Identity.Core.Resources;

namespace Identity.Application.Validators;

internal sealed class SignUpValidator : AbstractValidator<SignUp>
{
    public SignUpValidator()
    {
        RuleFor(p => p.Email).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(AccountRules.EmailMaxLength).MustBePlainEmailAddress();
        RuleFor(p => p.Language).OptionalLanguage();
    }
}

internal sealed class CompleteSignUpValidator : AbstractValidator<CompleteSignUp>
{
    public CompleteSignUpValidator()
    {
        RuleFor(p => p.Token).MaximumLength(AccountRules.TokenMaxLength);
        RuleFor(p => p.Password).NewPassword();
        RuleFor(p => p.AcceptTerms).Equal(true)
            .WithErrorCode(ValidationCodes.TermsNotAccepted)
            .WithMessage(_ => IdentityMessages.TermsNotAccepted);
        RuleFor(p => p.TermsVersion).NotEmpty().MaximumLength(32);
        RuleFor(p => p.Language).OptionalLanguage();
    }
}

internal static class SignUpLanguageRule
{
    public static void OptionalLanguage<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Must(value => value is null || PreferenceValues.TryParseLanguage(value, out _))
            .WithErrorCode(ValidationCodes.InvalidLanguage)
            .WithMessage(_ => string.Format(IdentityMessages.InvalidLanguage, string.Join(", ", PreferenceValues.Languages)));
}
