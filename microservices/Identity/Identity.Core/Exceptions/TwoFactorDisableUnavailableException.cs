using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>D1: the delayed switch-off of two-step verification is not enabled.</summary>
public sealed class TwoFactorDisableUnavailableException() : CustomException("Switching two-step verification off is temporarily unavailable")
{
    public override int StatusCode => 503;
    public override string Code => "TWO_FACTOR_DISABLE_UNAVAILABLE";
}
