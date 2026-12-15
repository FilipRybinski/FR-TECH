using FluentValidation;

namespace Identity.Application.Validators;

internal sealed class SignInValidator : AbstractValidator<Queries.SignIn.SignIn>
{
    public SignInValidator()
    {
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength);
        RuleFor(p => p.Password).NotEmpty().MaximumLength(AccountRules.SignInPasswordMaxLength);
    }
}

internal sealed class RequestEmailCodeValidator : AbstractValidator<Queries.SignIn.RequestEmailCode>
{
    public RequestEmailCodeValidator() =>
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength).MustBePlainEmailAddress();
}

internal sealed class SignInWithEmailCodeValidator : AbstractValidator<Queries.SignIn.SignInWithEmailCode>
{
    public SignInWithEmailCodeValidator()
    {
        RuleFor(p => p.Email).NotEmpty().MaximumLength(AccountRules.EmailMaxLength);
        // A malformed code is answered like a wrong one (and counted), not with a validation error: only the length is bounded.
        RuleFor(p => p.Code).NotEmpty().MaximumLength(32);
    }
}
