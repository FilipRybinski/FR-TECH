using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>
/// The account changed (its access stamp: address, password, role, a block, a deletion) after the sign-in was decided and
/// before its session was saved, or two-step verification was switched on (or off and on again) after the sign-in was decided
/// without the second step (that does not renew the stamp; it is compared by its activation time), so no session was started. The user signs in again.
/// </summary>
public sealed class AccountChangedException() : CustomException("The session expired")
{
    public override int StatusCode => 401;
    public override string Code => "SESSION_EXPIRED";
}
