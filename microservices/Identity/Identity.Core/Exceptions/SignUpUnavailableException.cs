using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

public sealed class SignUpUnavailableException() : CustomException("Sign-up with a link is temporarily unavailable")
{
    public override int StatusCode => 503;
    public override string Code => "SIGN_UP_UNAVAILABLE";
}
