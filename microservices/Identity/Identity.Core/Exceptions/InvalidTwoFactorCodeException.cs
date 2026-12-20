using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): wrong two-step code.</summary>
/// <param name="attemptsLeft">Failures left before the lockout of the two-step counter (the reset page says it); null = not told.</param>
public sealed class InvalidTwoFactorCodeException(int? attemptsLeft = null) : CustomException("Wrong two-step code")
{
    public override string Code => "INVALID_TWO_FACTOR_CODE";

    public override IReadOnlyDictionary<string, object?>? Details =>
        attemptsLeft is { } left ? new Dictionary<string, object?> { ["attemptsLeft"] = left } : null;
}
