using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>"Potwierdź, że to Ty": the action needs a fresh confirmation of the person (no proof in this browser).</summary>
public sealed class ReauthRequiredException() : CustomException("The action needs a fresh confirmation")
{
    public override int StatusCode => 403;
    public override string Code => "REAUTH_REQUIRED";
}

/// <summary>The confirmation of this browser is older than its validity ("Minęło 10 minut").</summary>
public sealed class ReauthExpiredException() : CustomException("The confirmation has expired")
{
    public override int StatusCode => 403;
    public override string Code => "REAUTH_EXPIRED";
}

/// <summary>The chosen way to confirm does not exist for this account (no password, no Google, no second step).</summary>
public sealed class ReauthMethodUnavailableException() : CustomException("This way of confirming is not available for the account")
{
    public override string Code => "REAUTH_METHOD_UNAVAILABLE";
}

/// <summary>The second step is asked for before the first one is confirmed.</summary>
public sealed class ReauthFirstStepRequiredException() : CustomException("Confirm the first step before the second one")
{
    public override string Code => "REAUTH_FIRST_STEP_REQUIRED";
}
