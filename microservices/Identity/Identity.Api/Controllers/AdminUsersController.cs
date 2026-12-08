using System.Security.Claims;
using Identity.Application.Admin;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

/// <summary>
/// Admin panel: users (ADMIN-PANEL § 3.2, HANDOFF "Zmiany kontraktu" 2026-12-06). Administrators only (decision D1:
/// no Moderator role); the frontend also requires the <c>management</c> feature flag (D6).
/// </summary>
[ApiController]
[Route("Identity/admin/users")]
[Authorize(Policy = AuthPolicies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminUsersController(
    IQueryHandler<ListAdminUsers, AdminUserPageDto> listHandler,
    IQueryHandler<GetAdminUser, AdminUserDto> getHandler,
    IQueryHandler<ExportAdminUsers, byte[]> exportHandler,
    IQueryHandler<GetUserAudit, AuditPageDto> auditHandler,
    ICommandHandler<ConfirmUserEmail> confirmHandler,
    ICommandHandler<ResendUserConfirmation> resendHandler,
    IQueryHandler<ChangeUserRole, AdminUserDto> roleHandler,
    IQueryHandler<SetUserModules, AdminUserDto> modulesHandler,
    IQueryHandler<BlockUser, AdminUserDto> blockHandler,
    IQueryHandler<UnblockUser, AdminUserDto> unblockHandler,
    ICommandHandler<DeleteUser> deleteHandler,
    IQueryHandler<RestoreUser, AdminUserDto> restoreHandler,
    IQueryHandler<BulkUserAction, BulkResultDto> bulkHandler,
    IQueryHandler<DisableUserTwoFactor, AdminUserDto> disableTwoFactorHandler) : ControllerBase
{
    /// <summary>"Użytkownicy": list with status tabs and counters.</summary>
    /// <param name="query">Part of the name, surname or e-mail.</param>
    /// <param name="status">active | pending | blocked | deleted (default: all but deleted).</param>
    /// <param name="role">User | Administrator.</param>
    /// <param name="cursor"><c>nextCursor</c> of the previous page.</param>
    /// <param name="limit">Default 20, at most 100.</param>
    [HttpGet]
    public async Task<ActionResult<AdminUserPageDto>> List([FromQuery] string? query, [FromQuery] string? status,
        [FromQuery] string? role, [FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken cancellationToken) =>
        Ok(await listHandler.HandleAsync(new ListAdminUsers(query, status, role, cursor, limit), cancellationToken));

    /// <summary>"Eksport CSV" of the filtered list (decision D5), at most 10 000 rows.</summary>
    [HttpGet("export")]
    public async Task<FileContentResult> Export([FromQuery] string? query, [FromQuery] string? status, [FromQuery] string? role,
        CancellationToken cancellationToken) =>
        File(await exportHandler.HandleAsync(new ExportAdminUsers(query, status, role), cancellationToken),
            "text/csv; charset=utf-8", "uzytkownicy.csv");

    /// <summary>"Szczegóły użytkownika". 404 <c>USER_NOT_FOUND</c>.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminUserDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await getHandler.HandleAsync(new GetAdminUser(id), cancellationToken));

    /// <summary>"Historia zmian", newest first.</summary>
    [HttpGet("{id:guid}/audit")]
    public async Task<ActionResult<AuditPageDto>> Audit(Guid id, [FromQuery] string? cursor, [FromQuery] int? limit,
        CancellationToken cancellationToken) =>
        Ok(await auditHandler.HandleAsync(new GetUserAudit(id, cursor, limit), cancellationToken));

    /// <summary>"Potwierdź konto". Idempotent; 409 <c>USER_DELETED</c>.</summary>
    [HttpPost("{id:guid}/confirm-email")]
    public async Task<ActionResult> ConfirmEmail(Guid id, CancellationToken cancellationToken)
    {
        await confirmHandler.HandleAsync(new ConfirmUserEmail(AdminId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>"Wyślij link ponownie". 409 <c>EMAIL_ALREADY_CONFIRMED</c>; 429 <c>TOO_MANY_ATTEMPTS</c> with <c>Retry-After</c>.</summary>
    [HttpPost("{id:guid}/resend-confirmation")]
    public async Task<ActionResult> ResendConfirmation(Guid id, CancellationToken cancellationToken)
    {
        await resendHandler.HandleAsync(new ResendUserConfirmation(AdminId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>"Rola". 409 <c>CANNOT_MODIFY_YOURSELF</c>, <c>LAST_ADMINISTRATOR</c>; e-mail to the user (decision D4).</summary>
    [HttpPut("{id:guid}/role")]
    public async Task<ActionResult<AdminUserDto>> ChangeRole(Guid id, ChangeRoleRequest request, CancellationToken cancellationToken) =>
        Ok(await roleHandler.HandleAsync(new ChangeUserRole(AdminId, id, request.Role), cancellationToken));

    /// <summary>"Dostęp do modułów": the full list of denied modules.</summary>
    [HttpPut("{id:guid}/modules")]
    public async Task<ActionResult<AdminUserDto>> SetModules(Guid id, SetModulesRequest request, CancellationToken cancellationToken) =>
        Ok(await modulesHandler.HandleAsync(new SetUserModules(AdminId, id, request.DeniedModules), cancellationToken));

    /// <summary>"Zablokuj". 409 <c>CANNOT_MODIFY_YOURSELF</c>, <c>LAST_ADMINISTRATOR</c>; sessions end at once (D2), e-mail (D4).</summary>
    [HttpPost("{id:guid}/block")]
    public async Task<ActionResult<AdminUserDto>> Block(Guid id, BlockUserRequest request, CancellationToken cancellationToken) =>
        Ok(await blockHandler.HandleAsync(new BlockUser(AdminId, id, request.Until, request.Reason, request.ShowReason), cancellationToken));

    /// <summary>"Odblokuj". Idempotent.</summary>
    [HttpDelete("{id:guid}/block")]
    public async Task<ActionResult<AdminUserDto>> Unblock(Guid id, CancellationToken cancellationToken) =>
        Ok(await unblockHandler.HandleAsync(new UnblockUser(AdminId, id), cancellationToken));

    /// <summary>"Usuń konto": soft deletion, removed for good after 30 days (decision D3). 409 like blocking.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await deleteHandler.HandleAsync(new DeleteUser(AdminId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>"Przywróć" a deleted account within the retention. Idempotent.</summary>
    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult<AdminUserDto>> Restore(Guid id, CancellationToken cancellationToken) =>
        Ok(await restoreHandler.HandleAsync(new RestoreUser(AdminId, id), cancellationToken));

    /// <summary>"Wyłącz 2FA" for a user who lost the phone and the recovery codes (D-U5). Idempotent; audited.</summary>
    [HttpPost("{id:guid}/two-factor/disable")]
    public async Task<ActionResult<AdminUserDto>> DisableTwoFactor(Guid id, CancellationToken cancellationToken) =>
        Ok(await disableTwoFactorHandler.HandleAsync(new DisableUserTwoFactor(AdminId, id), cancellationToken));

    /// <summary>Bulk bar and "Potwierdź wszystkie": always 200 with failures per account.</summary>
    [HttpPost("bulk")]
    public async Task<ActionResult<BulkResultDto>> Bulk(BulkUserRequest request, CancellationToken cancellationToken) =>
        Ok(await bulkHandler.HandleAsync(new BulkUserAction(AdminId, request.Action, request.Ids, request.Block), cancellationToken));

    /// <summary>The policy has authenticated the session cookie, so the id claim is there.</summary>
    private Guid AdminId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                       ?? throw new InvalidOperationException("Missing user id claim."));
}
