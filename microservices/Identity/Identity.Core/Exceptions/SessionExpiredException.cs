using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>No refresh token, or it expired, was revoked or was used again: the user must sign in.</summary>
public sealed class SessionExpiredException() : CustomException("The session expired")
{
    public override int StatusCode => 401;
    public override string Code => "SESSION_EXPIRED";
}
