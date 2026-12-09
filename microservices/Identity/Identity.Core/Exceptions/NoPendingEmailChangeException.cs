using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/ARCHITECTURE.md § 3.2): no e-mail change is pending.</summary>
public sealed class NoPendingEmailChangeException() : CustomException("No e-mail change is pending")
{
    public override string Code => "NO_PENDING_EMAIL_CHANGE";
}
