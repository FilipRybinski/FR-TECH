using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/USTAWIENIA-KONTA.md § 3a): two-step verification is already on.</summary>
public sealed class TwoFactorAlreadyEnabledException() : CustomException("Two-step verification is already on")
{
    public override string Code => "TWO_FACTOR_ALREADY_ENABLED";
}
