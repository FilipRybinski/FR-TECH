using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>D1: the browser is not in the account's list of trusted browsers (already removed or expired).</summary>
public sealed class TrustedBrowserNotFoundException() : CustomException("The browser is not trusted")
{
    public override int StatusCode => 404;
    public override string Code => "TRUSTED_BROWSER_NOT_FOUND";
}
