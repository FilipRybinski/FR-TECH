using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): two-step verification is off.</summary>
public sealed class TwoFactorNotEnabledException() : CustomException("Two-step verification is off")
{
    public override string Code => "TWO_FACTOR_NOT_ENABLED";
}
