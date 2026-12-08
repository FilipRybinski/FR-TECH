using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the current session cannot be revoked here.</summary>
public sealed class CannotRevokeCurrentSessionException() : CustomException("The current session cannot be revoked here")
{
    public override string Code => "CANNOT_REVOKE_CURRENT";
}
