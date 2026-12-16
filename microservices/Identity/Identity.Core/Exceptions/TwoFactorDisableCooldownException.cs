using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>D1: a new request is too soon after the previous one was cancelled, or the limit per period is used up.</summary>
public sealed class TwoFactorDisableCooldownException(TimeSpan retryAfter)
    : CustomException("A new request to switch two-step verification off is not possible yet")
{
    public override int StatusCode => 429;
    public override string Code => "TWO_FACTOR_DISABLE_COOLDOWN";
    public override TimeSpan? RetryAfter => retryAfter;
    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?>
    {
        ["retryAfterSeconds"] = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)),
    };
}
