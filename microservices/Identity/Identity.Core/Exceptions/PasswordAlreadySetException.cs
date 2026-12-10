using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the account already has a password.</summary>
public sealed class PasswordAlreadySetException() : CustomException("The account already has a password")
{
    public override string Code => "PASSWORD_ALREADY_SET";
}
