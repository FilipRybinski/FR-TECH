using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the two-step setup expired.</summary>
public sealed class TwoFactorSetupExpiredException() : CustomException("The two-step setup expired")
{
    public override string Code => "TWO_FACTOR_SETUP_EXPIRED";
}
