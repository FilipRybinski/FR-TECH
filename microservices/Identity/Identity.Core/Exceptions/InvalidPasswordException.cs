using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the current password is wrong.</summary>
public sealed class InvalidPasswordException() : CustomException("The current password is wrong")
{
    public override string Code => "INVALID_PASSWORD";
}
