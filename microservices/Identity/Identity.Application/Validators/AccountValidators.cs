using FluentValidation;
using Identity.Application.Account;

namespace Identity.Application.Validators;

/// <summary>D-U2: the same limits as the sign-up form (<see cref="SignUpValidator"/>) plus no control characters.</summary>
internal sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(p => p.Name).PersonName();
        RuleFor(p => p.Surname).PersonName();
    }
}
