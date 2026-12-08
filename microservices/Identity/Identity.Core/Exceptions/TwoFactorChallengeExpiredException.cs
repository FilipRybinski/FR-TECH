using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the two-step sign-in expired.</summary>
public sealed class TwoFactorChallengeExpiredException() : CustomException("The two-step sign-in expired")
{
    public override string Code => "TWO_FACTOR_CHALLENGE_EXPIRED";
}
