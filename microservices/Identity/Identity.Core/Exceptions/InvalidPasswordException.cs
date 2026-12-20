using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): the current password is wrong.</summary>
/// <param name="attemptsLeft">Failures left before the lockout (the re-authentication dialog says it); null = not told.</param>
public sealed class InvalidPasswordException(int? attemptsLeft = null) : CustomException("The current password is wrong")
{
    public override string Code => "INVALID_PASSWORD";

    public override IReadOnlyDictionary<string, object?>? Details =>
        attemptsLeft is { } left ? new Dictionary<string, object?> { ["attemptsLeft"] = left } : null;
}
