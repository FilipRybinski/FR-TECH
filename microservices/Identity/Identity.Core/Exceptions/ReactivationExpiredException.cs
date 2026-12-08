using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the reactivation ticket expired.</summary>
public sealed class ReactivationExpiredException() : CustomException("The reactivation ticket expired")
{
    public override string Code => "REACTIVATION_EXPIRED";
}
