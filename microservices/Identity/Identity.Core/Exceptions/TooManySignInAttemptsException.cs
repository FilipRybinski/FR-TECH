using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Too many failed sign-ins for the address: refused until the lockout ends (D-S3).</summary>
public sealed class TooManySignInAttemptsException(TimeSpan retryAfter)
    : CustomException("Too many failed sign-in attempts, try again later")
{
    public override int StatusCode => 429;
    public override string Code => "TOO_MANY_ATTEMPTS";
    public override TimeSpan? RetryAfter => retryAfter;
    public override object[] MessageArgs => [Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes))];

    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?>
    {
        ["retryAfterSeconds"] = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)),
    };
}
