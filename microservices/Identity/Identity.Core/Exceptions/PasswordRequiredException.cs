using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the account has no password yet.</summary>
public sealed class PasswordRequiredException() : CustomException("The account has no password yet")
{
    public override string Code => "PASSWORD_REQUIRED";
}
