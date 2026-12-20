using System.Security.Claims;
using Identity.Application.Account;
using Identity.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

/// <summary>
/// "Potwierdź, że to Ty" (docs/ARCHITECTURE.md § 3.2): a fresh confirmation of the signed-in person before a sensitive action.
/// The answer is a signed HttpOnly cookie (<c>__Host-frtech-reauth</c>, ten minutes, this browser only); the sensitive
/// endpoints refuse with 403 <c>REAUTH_REQUIRED</c> / <c>REAUTH_EXPIRED</c> without it. Wrong answers count on the sign-in
/// limits (429 <c>TOO_MANY_ATTEMPTS</c> with <c>retryAfterSeconds</c>).
/// </summary>
[ApiController]
[Route("Identity/Reauth")]
[Authorize(Policy = AuthPolicies.External)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReauthController : ControllerBase
{
    /// <summary>What the dialog starts with: is there a confirmation, which ways the account has.</summary>
    [HttpGet]
    public async Task<ActionResult<ReauthStatus>> Status(
        [FromServices] IQueryHandler<GetReauthStatus, ReauthStatus> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetReauthStatus(UserId), cancellationToken));

    /// <summary>The first way, the password. 400 <c>INVALID_PASSWORD</c> (<c>attemptsLeft</c>), <c>REAUTH_METHOD_UNAVAILABLE</c>; 429.</summary>
    [HttpPost("Password")]
    public async Task<ActionResult<ReauthResult>> Password(ReauthPasswordRequest request,
        [FromServices] IQueryHandler<ConfirmReauthPassword, ReauthResult> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ConfirmReauthPassword(UserId, request.Password), cancellationToken));

    /// <summary>The first way, a code by e-mail: asks for the code. 200 with the seconds until another may be asked; 429.</summary>
    [HttpPost("EmailCode/Request")]
    public async Task<ActionResult<ReauthCodeSentDto>> RequestEmailCode(
        [FromServices] IQueryHandler<RequestReauthEmailCode, ReauthCodeSentDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RequestReauthEmailCode(UserId), cancellationToken));

    /// <summary>The first way, a code by e-mail: the code. 400 <c>INVALID_SIGN_IN_CODE</c>; 429.</summary>
    [HttpPost("EmailCode")]
    public async Task<ActionResult<ReauthResult>> EmailCode(ReauthCodeRequest request,
        [FromServices] IQueryHandler<ConfirmReauthEmailCode, ReauthResult> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ConfirmReauthEmailCode(UserId, request.Code), cancellationToken));

    /// <summary>The second step: an app code or a recovery code. 400 <c>INVALID_TWO_FACTOR_CODE</c>, <c>REAUTH_FIRST_STEP_REQUIRED</c>; 429.</summary>
    [HttpPost("TwoFactor")]
    public async Task<ActionResult<ReauthResult>> TwoFactor(ReauthTwoFactorRequest request,
        [FromServices] IQueryHandler<ConfirmReauthTwoFactor, ReauthResult> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ConfirmReauthTwoFactor(UserId, request.Code, request.RecoveryCode), cancellationToken));

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
