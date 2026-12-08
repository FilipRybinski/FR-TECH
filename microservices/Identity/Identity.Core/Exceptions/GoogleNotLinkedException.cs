using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): no google account is connected.</summary>
public sealed class GoogleNotLinkedException() : CustomException("No Google account is connected")
{
    public override string Code => "GOOGLE_NOT_LINKED";
}
