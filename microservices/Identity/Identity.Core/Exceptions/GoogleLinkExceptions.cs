using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>"Połączenie wygasło": the request to connect Google is older than ten minutes.</summary>
public sealed class GoogleLinkExpiredException() : CustomException("The request to connect Google has expired")
{
    public override string Code => "GOOGLE_LINK_EXPIRED";
}

/// <summary>
/// "Nie dokończymy połączenia": no request in this browser, another account, already used, or the sign-in is older than the
/// request. One answer for all of them, so it tells nothing about the account.
/// </summary>
public sealed class GoogleLinkUnavailableException() : CustomException("The request to connect Google cannot be finished")
{
    public override string Code => "GOOGLE_LINK_UNAVAILABLE";
}
