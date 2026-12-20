using Shared.Infrastructure.Documentation;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Commands.Unsubscribe;
using Identity.Application.Commands.UpdatePreferences;
using Identity.Application.Handlers.IsAuthorized;
using Identity.Application.Handlers.Logout;
using Identity.Application.Queries.RefreshSession;
using Identity.Application.Queries.SignIn;
using Identity.Application.Queries.SignUp;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

[ApiController]
[Route("[controller]/[action]")]
// Authentication responses are personal: no browser, proxy or the gateway cache may store them.
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IdentityController(
    ICommandHandler<SignUp> signUpHandler,
    ICommandHandler<CompleteSignUp> completeSignUpHandler,
    IQueryHandler<SignIn, SignInOutcome> signInHandler,
    IQueryHandler<RefreshSession, IdentityDto> refreshSessionHandler,
    IAuthorizedHandler authorizedHandler,
    ILogoutHandler logoutHandler,
    ICommandHandler<ForgotPassword> forgotPasswordHandler,
    ICommandHandler<ResetPassword> resetPasswordHandler,
    IQueryHandler<UpdatePreferences, PreferencesDto> updatePreferencesHandler,
    IQueryHandler<Unsubscribe, UnsubscribedDto> unsubscribeHandler,
    IQueryHandler<ValidateResetPassword, ResetPasswordCheckDto> validateResetPasswordHandler)
    : ControllerBase
{
    /// <summary>Requests a registration e-mail. 204 for every admitted address; 429 for the network limit or 503 while disabled.</summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult> SignUp(SignUp command, CancellationToken cancellationToken)
    {
        await signUpHandler.HandleAsync(command, cancellationToken);
        return NoContent();
    }

    /// <summary>Activates an account from a receipt link. 400 InvalidAccountLink, 409 TERMS_CHANGED or 429 at the activation limit.</summary>
    [HttpPost("/Identity/SignUp/Complete")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> CompleteSignUp(CompleteSignUp command, CancellationToken cancellationToken)
    {
        await completeSignUpHandler.HandleAsync(command, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Sign-in (screen <c>Login</c>). <c>rememberMe</c>: stay signed in for 30 days instead of until the browser closes.
    /// Sets the cookies <c>token</c> (JWT, 15 min) and <c>refresh_token</c> (path <c>/Identity</c>).
    /// 400 <c>InvalidCredentials</c>; 429 <c>TOO_MANY_ATTEMPTS</c> with <c>Retry-After</c> after 5 failures in 15 min (5 min lockout);
    /// 403 <c>ACCOUNT_BLOCKED</c>. Without cookies, 200 <c>{ code: TWO_FACTOR_REQUIRED,
    /// challenge }</c> (then <c>SignIn/TwoFactor</c>) or <c>{ code: ACCOUNT_DEACTIVATED | ACCOUNT_PENDING_DELETION,
    /// reactivation, deletionAt }</c> (then <c>ReactivateAccount</c>), docs/ARCHITECTURE.md § 3.2
    /// </summary>
    [HttpPost]
    [ProducesResponseType<IdentityDto>(StatusCodes.Status200OK)]
    [OpenApiSchema(typeof(SignInStepDto))]
    public async Task<IActionResult> SignIn(SignIn command, CancellationToken cancellationToken)
    {
        return SignInResponse.From(await signInHandler.HandleAsync(command, cancellationToken));
    }

    /// <summary>
    /// Renews the session from the <c>refresh_token</c> cookie: new <c>token</c> and <c>refresh_token</c> cookies.
    /// Called by the frontend after a 401. 401 <c>SESSION_EXPIRED</c> (cookies removed): sign in again; 403 <c>ACCOUNT_BLOCKED</c>.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<IdentityDto>> Refresh(CancellationToken cancellationToken)
    {
        return Ok(await refreshSessionHandler.HandleAsync(new RefreshSession(), cancellationToken));
    }

    /// <summary>Signs out on this device (revokes its refresh token); works with an expired session too.</summary>
    [HttpPost]
    public async Task<ActionResult<bool>> Logout(CancellationToken cancellationToken)
    {
        return await logoutHandler.HandleAsync(cancellationToken);
    }

    [HttpGet]
    public async Task<ActionResult<IdentityDto?>> IsAuthorized(CancellationToken cancellationToken)
    {
        return Ok(await authorizedHandler.HandleAsync(cancellationToken));
    }

    /// <summary>Sends a password reset link. 204 for every well-formed address, so it does not reveal whether the account exists; 400 <c>VALIDATION_FAILED</c> for a malformed one.</summary>
    [HttpPost]
    public async Task<ActionResult> ForgotPassword(ForgotPassword command, CancellationToken cancellationToken)
    {
        await forgotPasswordHandler.HandleAsync(command, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Asks whether a reset link still works, so the page shows "Link wygasł" upfront. Read only: the link is not used up, and an
    /// unknown, used or expired link, or one of a missing account, all give the same 400 <c>InvalidAccountLink</c>. 200
    /// <c>{ twoFactorRequired }</c> otherwise: the page then shows the two steps upfront.
    /// </summary>
    [HttpPost("/Identity/ResetPassword/Check")]
    [ProducesResponseType<ResetPasswordCheckDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ResetPasswordCheckDto>> CheckResetPassword(ValidateResetPassword query, CancellationToken cancellationToken) =>
        Ok(await validateResetPasswordHandler.HandleAsync(query, cancellationToken));

    /// <summary>Sets a new password. 400 <c>InvalidAccountLink</c> when the link is invalid, expired or used.</summary>
    [HttpPost]
    public async Task<ActionResult> ResetPassword(ResetPassword command, CancellationToken cancellationToken)
    {
        await resetPasswordHandler.HandleAsync(command, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Partial update of the signed-in user's preferences (theme, language, e-mail notifications): omitted fields stay as they are.
    /// Returns the full preferences. Idempotent; 400 on an unknown theme or language.
    /// </summary>
    [Authorize(Policy = AuthPolicies.External)]
    [HttpPost]
    public async Task<ActionResult<PreferencesDto>> UpdatePreferences(UpdatePreferences command, CancellationToken cancellationToken)
    {
        return Ok(await updatePreferencesHandler.HandleAsync(command, cancellationToken));
    }

    /// <summary>
    /// Turns off e-mail notifications with the token from a notification e-mail; no sign-in needed. Repeating it is harmless.
    /// 200 with the masked address; 400 <c>InvalidAccountLink</c> when the link is invalid or expired.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<UnsubscribedDto>> Unsubscribe(Unsubscribe command, CancellationToken cancellationToken)
    {
        return Ok(await unsubscribeHandler.HandleAsync(command, cancellationToken));
    }
}
