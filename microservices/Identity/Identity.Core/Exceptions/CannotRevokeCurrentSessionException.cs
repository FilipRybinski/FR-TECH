using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the current session cannot be revoked here.</summary>
public sealed class CannotRevokeCurrentSessionException() : CustomException("The current session cannot be revoked here")
{
    public override string Code => "CANNOT_REVOKE_CURRENT";
}
