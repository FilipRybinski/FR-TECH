using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>Account settings (docs/archive/ACCOUNT-SETTINGS.md § 3a): the session does not exist or ended.</summary>
public sealed class SessionNotFoundException() : CustomException("The session does not exist or ended")
{
    public override int StatusCode => 404;
    public override string Code => "SESSION_NOT_FOUND";
}
