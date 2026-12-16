using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>A password reset of an account with two-step verification came without a code (KON-R02); nothing was changed.</summary>
public sealed class TwoFactorStepRequiredException() : CustomException("A code of two-step verification is required")
{
    public override string Code => "TWO_FACTOR_REQUIRED";
    public override string MessageKey => "TwoFactorStepRequired";
}
