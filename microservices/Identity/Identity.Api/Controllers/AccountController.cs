using Shared.Infrastructure.Documentation;
using System.Security.Claims;
using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

/// <summary>
/// The user's own account settings, screen <c>/app/settings</c>, and the sign-in steps they add (docs/ARCHITECTURE.md § 3.2
/// § 3). URLs keep the Identity convention <c>/Identity/ActionName</c>. Handlers come per action ([FromServices]).
/// Wrong passwords and codes count toward the sign-in limit of the address (429 <c>TOO_MANY_ATTEMPTS</c>).
/// </summary>
[ApiController]
[Route("Identity")]
[Authorize(Policy = AuthPolicies.External)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountController : ControllerBase
{
    /// <summary>Settings of the signed-in user (tabs Profil, Bezpieczeństwo, Konto). 404 <c>UserNotFound</c>.</summary>
    [HttpGet("Account")]
    public async Task<ActionResult<AccountDto>> Account(
        [FromServices] IQueryHandler<GetAccount, AccountDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetAccount(UserId), cancellationToken));

    // ---- Password (D-U1, D-U4) ----

    /// <summary>
    /// 204; other devices signed out. 400 <c>INVALID_PASSWORD</c>, <c>PASSWORD_REQUIRED</c>; validation
    /// <c>PASSWORD_UNCHANGED</c>, <c>PASSWORD_NEEDS_DIGIT</c>, <c>MinimumLength</c>, <c>MaximumLength</c>.
    /// </summary>
    [HttpPost("ChangePassword")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request,
        [FromServices] ICommandHandler<ChangePassword> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new ChangePassword(UserId, request.CurrentPassword, request.NewPassword), cancellationToken);
        return NoContent();
    }

    /// <summary>Account without a password: e-mails a link to set one. 204; 400 <c>PASSWORD_ALREADY_SET</c>.</summary>
    [HttpPost("SendSetPasswordLink")]
    public async Task<IActionResult> SendSetPasswordLink(
        [FromServices] ICommandHandler<SendSetPasswordLink> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new SendSetPasswordLink(UserId), cancellationToken);
        return NoContent();
    }

    // ---- E-mail change (D-U3) ----

    /// <summary>204. 403 <c>REAUTH_REQUIRED</c>, <c>REAUTH_EXPIRED</c>; 400 <c>EMAIL_UNCHANGED</c>, <c>EMAIL_TAKEN</c>.</summary>
    [HttpPost("RequestEmailChange")]
    public async Task<IActionResult> RequestEmailChange(RequestEmailChangeRequest request,
        [FromServices] ICommandHandler<RequestEmailChange> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new RequestEmailChange(UserId, request.NewEmail), cancellationToken);
        return NoContent();
    }

    /// <summary>204. 400 <c>NO_PENDING_EMAIL_CHANGE</c>.</summary>
    [HttpPost("ResendEmailChange")]
    public async Task<IActionResult> ResendEmailChange(
        [FromServices] ICommandHandler<ResendEmailChange> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new ResendEmailChange(UserId), cancellationToken);
        return NoContent();
    }

    /// <summary>204. 400 <c>NO_PENDING_EMAIL_CHANGE</c>.</summary>
    [HttpPost("CancelEmailChange")]
    public async Task<IActionResult> CancelEmailChange(
        [FromServices] ICommandHandler<CancelEmailChange> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new CancelEmailChange(UserId), cancellationToken);
        return NoContent();
    }

    /// <summary>Link from the new mailbox (page <c>/confirm-email-change</c>). 200 <c>{ email }</c>; 400 <c>InvalidAccountLink</c>, <c>EMAIL_TAKEN</c>.</summary>
    [AllowAnonymous]
    [HttpPost("ConfirmEmailChange")]
    public async Task<ActionResult<EmailChangedDto>> ConfirmEmailChange(TokenRequest request,
        [FromServices] IQueryHandler<ConfirmEmailChange, EmailChangedDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ConfirmEmailChange(request.Token), cancellationToken));

    // ---- Two-step verification (D-U5) ----

    /// <summary>Wizard step 1. 200 <c>{ secret, otpauthUri }</c>; 400 <c>INVALID_PASSWORD</c>, <c>PASSWORD_REQUIRED</c>, <c>TWO_FACTOR_ALREADY_ENABLED</c>.</summary>
    [HttpPost("TwoFactor/Setup")]
    public async Task<ActionResult<TwoFactorSetupDto>> SetupTwoFactor(PasswordRequest request,
        [FromServices] IQueryHandler<SetupTwoFactor, TwoFactorSetupDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new SetupTwoFactor(UserId, request.Password), cancellationToken));

    /// <summary>Wizard step 3. 200 <c>{ recoveryCodes }</c>; 400 <c>INVALID_TWO_FACTOR_CODE</c>, <c>TWO_FACTOR_SETUP_EXPIRED</c>.</summary>
    [HttpPost("TwoFactor/Enable")]
    public async Task<ActionResult<RecoveryCodesDto>> EnableTwoFactor(CodeRequest request,
        [FromServices] IQueryHandler<EnableTwoFactor, RecoveryCodesDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new EnableTwoFactor(UserId, request.Code), cancellationToken));

    /// <summary>204. 400 <c>INVALID_PASSWORD</c>, <c>INVALID_TWO_FACTOR_CODE</c>, <c>TWO_FACTOR_NOT_ENABLED</c>.</summary>
    [HttpPost("TwoFactor/Disable")]
    public async Task<IActionResult> DisableTwoFactor(DisableTwoFactorRequest request,
        [FromServices] ICommandHandler<DisableTwoFactor> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new DisableTwoFactor(UserId, request.Password, request.Code), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// D1, step 1 (anonymous): "send me the link that switches two-step verification off". 204 for every well-formed address
    /// (no hint whether the account exists or the mail was held back); 503 <c>TWO_FACTOR_DISABLE_UNAVAILABLE</c> while the
    /// feature is off. The mail carries a link to <c>DisableTwoFactorUrl#token=...</c>, valid 15 minutes.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest/Link")]
    public async Task<IActionResult> RequestTwoFactorDisableLink(RequestTwoFactorDisableLink request,
        [FromServices] ICommandHandler<RequestTwoFactorDisableLink> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(request, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// D1, step 2 (anonymous): the token of the link and, when the user knows it, the password. 200 <c>{ pending: { id, mode,
    /// requestedAt, deadlineAt } }</c>; mode <c>trusted</c> (password and a trusted browser) or <c>untrusted</c>. A request that
    /// already waits is returned unchanged. 400 <c>INVALID_ACCOUNT_LINK</c>, <c>INVALID_PASSWORD</c>; 429
    /// <c>TWO_FACTOR_DISABLE_COOLDOWN</c> / <c>TOO_MANY_ATTEMPTS</c>; 503 <c>TWO_FACTOR_DISABLE_UNAVAILABLE</c>.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest")]
    public async Task<ActionResult<TwoFactorDisableStatusDto>> StartTwoFactorDisable(StartTwoFactorDisable request,
        [FromServices] IQueryHandler<StartTwoFactorDisable, TwoFactorDisableStatusDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request, cancellationToken));

    /// <summary>
    /// D1, step 2a (anonymous): the page of the mailbox link asks which delay this browser would get, before the password is
    /// typed. Read only: 200 <c>{ state, trustedBrowser, passwordRequired, pending, maskedEmail }</c> (trusted = this browser's own
    /// cookie is trusted for the account and the account has a password). A link that already started a request answers with what
    /// became of it: <c>state</c> <c>pending</c> / <c>cancelled</c> / <c>disabled</c>. 400 <c>INVALID_ACCOUNT_LINK</c>;
    /// 503 <c>TWO_FACTOR_DISABLE_UNAVAILABLE</c> (only for a new link).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest/Check")]
    public async Task<ActionResult<TwoFactorDisableCheckDto>> CheckTwoFactorDisable(ValidateTwoFactorDisable request,
        [FromServices] IQueryHandler<ValidateTwoFactorDisable, TwoFactorDisableCheckDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request, cancellationToken));

    /// <summary>
    /// D1, "Anuluj prośbę" of the page after the request (anonymous): the mailbox link that started the request cancels it while
    /// it waits. 200 as <c>TwoFactorDisable/Check</c>: <c>state</c> <c>cancelled</c> (or <c>disabled</c> when the delay ended first);
    /// 400 <c>INVALID_ACCOUNT_LINK</c>. A confirmation e-mail goes to the account.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest/Cancel")]
    public async Task<ActionResult<TwoFactorDisableCheckDto>> CancelTwoFactorDisableByLink(CancelTwoFactorDisableByLink request,
        [FromServices] IQueryHandler<CancelTwoFactorDisableByLink, TwoFactorDisableCheckDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request, cancellationToken));

    /// <summary>The banner (N2): 200 <c>{ pending: null | { id, mode, requestedAt, deadlineAt } }</c>; the same is in <c>Account.twoFactorDisable</c>.</summary>
    [HttpGet("TwoFactor/DisableRequest")]
    public async Task<ActionResult<TwoFactorDisableStatusDto>> TwoFactorDisableStatus(
        [FromServices] IQueryHandler<GetTwoFactorDisable, TwoFactorDisableStatusDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetTwoFactorDisable(UserId), cancellationToken));

    /// <summary>"Anuluj": 204, also when nothing waits.</summary>
    [HttpDelete("TwoFactor/DisableRequest")]
    public async Task<IActionResult> CancelTwoFactorDisable(
        [FromServices] ICommandHandler<CancelTwoFactorDisable> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new CancelTwoFactorDisable(UserId), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// "To nie ja", step 1 (anonymous): the page of the mail link asks whether the token works. Read only, nothing changes:
    /// 200 <c>{ expiresAt }</c> or 400 <c>INVALID_ACCOUNT_LINK</c> (unknown, used or older than 7 days).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest/NotMe/Check")]
    public async Task<ActionResult<TwoFactorDisableNotMeDto>> CheckTwoFactorDisableNotMe(ValidateTwoFactorDisableNotMe request,
        [FromServices] IQueryHandler<ValidateTwoFactorDisableNotMe, TwoFactorDisableNotMeDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(request, cancellationToken));

    /// <summary>
    /// "To nie ja", step 2 (anonymous): the click. Cancels the request, disconnects a Google account connected within the last 7
    /// days, ends all sessions, withdraws trusted browsers and forces a new password (a set-password mail is sent). 204;
    /// 400 <c>INVALID_ACCOUNT_LINK</c> on the second use and after 7 days.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("TwoFactor/DisableRequest/NotMe")]
    public async Task<IActionResult> ConfirmTwoFactorDisableNotMe(ConfirmTwoFactorDisableNotMe request,
        [FromServices] ICommandHandler<ConfirmTwoFactorDisableNotMe> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(request, cancellationToken);
        return NoContent();
    }

    /// <summary>Browsers trusted after the second step (D1): 200 <c>[{ id, label, trustedAt, lastUsedAt, expiresAt, current }]</c>.</summary>
    [HttpGet("TwoFactor/TrustedBrowsers")]
    public async Task<ActionResult<IReadOnlyList<TrustedBrowserDto>>> TrustedBrowsers(
        [FromServices] IQueryHandler<GetTrustedBrowsers, IReadOnlyList<TrustedBrowserDto>> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetTrustedBrowsers(UserId), cancellationToken));

    /// <summary>"Usuń": 204; 403 <c>REAUTH_REQUIRED</c>, <c>REAUTH_EXPIRED</c>; 404 <c>TRUSTED_BROWSER_NOT_FOUND</c>.</summary>
    [HttpDelete("TwoFactor/TrustedBrowsers/{id}")]
    public async Task<IActionResult> RemoveTrustedBrowser(string id,
        [FromServices] ICommandHandler<RemoveTrustedBrowser> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new RemoveTrustedBrowser(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>"Usuń wszystkie": 204 (also when none was trusted); 403 <c>REAUTH_REQUIRED</c>, <c>REAUTH_EXPIRED</c>.</summary>
    [HttpPost("TwoFactor/TrustedBrowsers/RemoveAll")]
    public async Task<IActionResult> RemoveAllTrustedBrowsers(
        [FromServices] ICommandHandler<RemoveAllTrustedBrowsers> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new RemoveAllTrustedBrowsers(UserId), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Password and a code from the app or an old recovery code. 200 <c>{ recoveryCodes }</c>; the old codes stop working and
    /// an e-mail says so. 400 <c>INVALID_PASSWORD</c>, <c>INVALID_TWO_FACTOR_CODE</c>, <c>TWO_FACTOR_NOT_ENABLED</c>; 429.
    /// </summary>
    [HttpPost("TwoFactor/RecoveryCodes")]
    public async Task<ActionResult<RecoveryCodesDto>> RecoveryCodes(RegenerateRecoveryCodesRequest request,
        [FromServices] IQueryHandler<RegenerateRecoveryCodes, RecoveryCodesDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RegenerateRecoveryCodes(UserId, request.Password, request.Code), cancellationToken));

    /// <summary>
    /// Second step of a password sign-in. 200 <c>IdentityDto</c> (cookies set) or <c>{ code: ACCOUNT_DEACTIVATED |
    /// ACCOUNT_PENDING_DELETION, reactivation, deletionAt }</c>. 400 <c>INVALID_TWO_FACTOR_CODE</c>,
    /// <c>TWO_FACTOR_CHALLENGE_EXPIRED</c>; 429 <c>TOO_MANY_ATTEMPTS</c>.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("SignIn/TwoFactor")]
    [ProducesResponseType<IdentityDto>(StatusCodes.Status200OK)]
    [OpenApiSchema(typeof(SignInStepDto))]
    public async Task<IActionResult> SignInTwoFactor(SignInTwoFactor request,
        [FromServices] IQueryHandler<SignInTwoFactor, SignInOutcome> handler, CancellationToken cancellationToken) =>
        SignInResponse.From(await handler.HandleAsync(request, cancellationToken));

    /// <summary>
    /// "Zaloguj kodem z e-maila", step 1: asks for a six-digit code. 204 for every well-formed address, so it does not
    /// reveal whether the account exists, is confirmed or blocked, or whether the e-mail was sent or held back by a
    /// cooldown or limit. 400 <c>VALIDATION_FAILED</c> for a malformed address (only a plain <c>user@host</c> is accepted);
    /// 429 <c>TOO_MANY_ATTEMPTS</c> (<c>Retry-After</c>) while the address is locked by the sign-in limit, or from the Gateway
    /// when one IP asks too often. None of these answers depends on whether the account exists.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("SignIn/Code/Request")]
    public async Task<IActionResult> RequestEmailCode(RequestEmailCode request,
        [FromServices] ICommandHandler<RequestEmailCode> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(request, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// "Zaloguj kodem z e-maila", step 2: address and code. 200 <c>IdentityDto</c> (cookies set), or <c>{ code:
    /// TWO_FACTOR_REQUIRED, challenge }</c> (then <c>SignIn/TwoFactor</c>), or <c>{ code: ACCOUNT_DEACTIVATED |
    /// ACCOUNT_PENDING_DELETION, reactivation, deletionAt }</c>. 400 <c>INVALID_SIGN_IN_CODE</c> (wrong, used, expired, replaced
    /// after an account change, blocked account, or no account: one answer); 400 <c>VALIDATION_FAILED</c> for a malformed
    /// address or code; 429 <c>TOO_MANY_ATTEMPTS</c> (lockout of the address, or the Gateway limit per IP).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("SignIn/Code")]
    [ProducesResponseType<IdentityDto>(StatusCodes.Status200OK)]
    [OpenApiSchema(typeof(SignInStepDto))]
    public async Task<IActionResult> SignInWithEmailCode(SignInWithEmailCode request,
        [FromServices] IQueryHandler<SignInWithEmailCode, SignInOutcome> handler, CancellationToken cancellationToken) =>
        SignInResponse.From(await handler.HandleAsync(request, cancellationToken));

    // ---- Google (D-U6) ----

    /// <summary>204. 403 <c>REAUTH_REQUIRED</c>, <c>REAUTH_EXPIRED</c>; 400 <c>PASSWORD_REQUIRED</c>, <c>GOOGLE_NOT_LINKED</c>.</summary>
    [HttpPost("Google/Unlink")]
    public async Task<IActionResult> UnlinkGoogle(
        [FromServices] ICommandHandler<UnlinkGoogle> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new UnlinkGoogle(UserId), cancellationToken);
        return NoContent();
    }

    // ---- Sessions (D-U7) ----

    /// <summary>Signed-in devices, this one first (<c>current: true</c>).</summary>
    [HttpGet("Sessions")]
    public async Task<ActionResult<IReadOnlyList<SessionDto>>> Sessions(
        [FromServices] IQueryHandler<GetSessions, IReadOnlyList<SessionDto>> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetSessions(UserId), cancellationToken));

    /// <summary>Signs the device out at once. 204; 404 <c>SESSION_NOT_FOUND</c>; 400 <c>CANNOT_REVOKE_CURRENT</c>.</summary>
    [HttpDelete("Sessions/{id:guid}")]
    public async Task<IActionResult> RevokeSession(Guid id,
        [FromServices] ICommandHandler<RevokeSession> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new RevokeSession(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>"Wyloguj wszystkie inne". 200 <c>{ revoked }</c>.</summary>
    [HttpPost("Sessions/RevokeOthers")]
    public async Task<ActionResult<RevokedSessionsDto>> RevokeOtherSessions(
        [FromServices] IQueryHandler<RevokeOtherSessions, RevokedSessionsDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RevokeOtherSessions(UserId), cancellationToken));

    // ---- Deactivation and deletion (D-U8) ----

    /// <summary>
    /// 204: deactivated and signed out (account with a password). 202: confirmation link sent (account without one).
    /// 400 <c>INVALID_PASSWORD</c>; 409 <c>LAST_ADMINISTRATOR</c>.
    /// </summary>
    [HttpPost("DeactivateAccount")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> DeactivateAccount(DeactivateAccountRequest request,
        [FromServices] IQueryHandler<DeactivateAccount, bool> handler, CancellationToken cancellationToken) =>
        await handler.HandleAsync(new DeactivateAccount(UserId, request.Password), cancellationToken)
            ? NoContent()
            : Accepted();

    /// <summary>
    /// 200 <c>{ action: "delete", deletionAt }</c>: deleted in 30 days unless the user signs in, signed out.
    /// 403 <c>REAUTH_REQUIRED</c>, <c>REAUTH_EXPIRED</c>; 400 <c>CONFIRMATION_MISMATCH</c>; 409 <c>LAST_ADMINISTRATOR</c>.
    /// </summary>
    [HttpPost("DeleteAccount")]
    [ProducesResponseType<AccountActionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> DeleteAccount(DeleteAccountRequest request,
        [FromServices] IQueryHandler<DeleteAccount, AccountActionDto?> handler, CancellationToken cancellationToken) =>
        await handler.HandleAsync(new DeleteAccount(UserId, request.Confirmation), cancellationToken) is { } done
            ? Ok(done)
            : Accepted();

    /// <summary>Link of an account without a password (page <c>/confirm-account-action</c>). 200 <c>{ action, deletionAt? }</c>; 400 <c>InvalidAccountLink</c>.</summary>
    [AllowAnonymous]
    [HttpPost("ConfirmAccountAction")]
    public async Task<ActionResult<AccountActionDto>> ConfirmAccountAction(TokenRequest request,
        [FromServices] IQueryHandler<ConfirmAccountAction, AccountActionDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ConfirmAccountAction(request.Token), cancellationToken));

    /// <summary>"Aktywuj konto" / "Przywróć konto" after signing in. 200 <c>IdentityDto</c> (cookies); 400 <c>REACTIVATION_EXPIRED</c>.</summary>
    [AllowAnonymous]
    [HttpPost("ReactivateAccount")]
    public async Task<ActionResult<IdentityDto>> ReactivateAccount(ReactivateAccountRequest request,
        [FromServices] IQueryHandler<ReactivateAccount, IdentityDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ReactivateAccount(request.Reactivation), cancellationToken));

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                      ?? throw new InvalidOperationException("Missing user id claim."));
}

/// <summary>A sign-in answer: the user, or the next step (both 200; only the user comes with cookies).</summary>
internal static class SignInResponse
{
    public static IActionResult From(SignInOutcome outcome) =>
        outcome.User is { } user ? new OkObjectResult(user) : new OkObjectResult(outcome.Step);
}
