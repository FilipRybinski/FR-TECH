using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the current password is wrong.</summary>
public sealed class InvalidPasswordException() : CustomException("The current password is wrong")
{
    public override string Code => "INVALID_PASSWORD";
}
