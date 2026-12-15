using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>
/// Sign-in with an e-mailed code (docs/ARCHITECTURE.md § 3.2 D-U11): the code is wrong, used, expired, or the address has
/// no account. One answer for all of them, so the form does not reveal which accounts exist.
/// </summary>
public sealed class InvalidSignInCodeException() : CustomException("Wrong or expired sign-in code")
{
    public override string Code => "INVALID_SIGN_IN_CODE";
}
