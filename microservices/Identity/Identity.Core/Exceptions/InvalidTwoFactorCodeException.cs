using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/USTAWIENIA-KONTA.md § 3a): wrong two-step code.</summary>
public sealed class InvalidTwoFactorCodeException() : CustomException("Wrong two-step code")
{
    public override string Code => "INVALID_TWO_FACTOR_CODE";
}
