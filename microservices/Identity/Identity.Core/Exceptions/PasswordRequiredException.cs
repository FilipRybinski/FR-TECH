using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/USTAWIENIA-KONTA.md § 3a): the account has no password yet.</summary>
public sealed class PasswordRequiredException() : CustomException("The account has no password yet")
{
    public override string Code => "PASSWORD_REQUIRED";
}
