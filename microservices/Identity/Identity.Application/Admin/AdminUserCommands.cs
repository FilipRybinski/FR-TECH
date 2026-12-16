using Identity.Core.Configuration;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Dictionary;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Shared.Core.Abstractions;

namespace Identity.Application.Admin;

// Administrator actions on one account (docs/ARCHITECTURE.md § 6). Each loads the account, checks the safeguards before
// changing anything (so a refused action leaves nothing to save), writes the audit entry and saves once.

/// <summary>"Potwierdź konto": confirms the e-mail address by hand. Idempotent.</summary>
public sealed record ConfirmUserEmail(Guid ActorId, Guid UserId) : ICommand;

public sealed class ConfirmUserEmailHandler(
    AdminUserChanges changes,
    IUnitOfWork unitOfWork,
    IPasswordManager passwordManager,
    IUserSessionRepository sessions,
    IEmailSignInCodeRepository signInCodes) : ICommandHandler<ConfirmUserEmail>
{
    public async Task HandleAsync(ConfirmUserEmail command, CancellationToken cancellationToken)
    {
        // The person who typed the address never proved the mailbox, so the password they chose is replaced with a random one
        // nobody knows (they set their own with the e-mailed link). Hashed outside the transaction: it is slow on purpose.
        var randomPassword = passwordManager.Secure(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // The row is locked first and the state read under the lock: a sign-up that claims the same address, a block or a
            // deletion either committed before (and is seen here) or waits until this one is done.
            var user = await changes.LoadActiveLockedAsync(command.UserId, ct);
            if (!user.ConfirmByAdmin(randomPassword, changes.Now))
            {
                return;
            }

            await changes.AuditAsync(user.Id, command.ActorId, AuditActions.EmailConfirmedByAdmin, null, ct);
            await changes.PublishAccessChangedAsync(user, ct);
            await changes.SaveAsync(ct);
            await sessions.RevokeAllAsync(user.Id, null, null, changes.Now, ct);
            await signInCodes.DeleteForUserAsync(user.Id, ct);
        }, cancellationToken);
    }
}

/// <summary>Sends a new registration link. 409 when confirmed; 429 within a minute of the previous one sent from the panel.</summary>
public sealed record ResendUserConfirmation(Guid ActorId, Guid UserId) : ICommand;

public sealed class ResendUserConfirmationHandler(
    AdminUserChanges changes,
    IAdminUserRepository repository,
    IMessagePublisher publisher, IOptions<SignInCodeConfiguration> features) : ICommandHandler<ResendUserConfirmation>
{
    /// <summary>How soon the administrator can ask the queue again.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    public async Task HandleAsync(ResendUserConfirmation command, CancellationToken cancellationToken)
    {
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        if (user.IsEmailConfirmed)
        {
            throw new EmailAlreadyConfirmedException();
        }

        if (await repository.GetLastAuditAtAsync(user.Id, AuditActions.ConfirmationResent, cancellationToken) is { } last
            && changes.Now - last < Cooldown)
        {
            throw new ConfirmationThrottledException(Cooldown - (changes.Now - last));
        }

        if (!features.Value.SignUpLinkEnabled) throw new SignUpUnavailableException();

        await publisher.PublishAsync(new SendAccountEmail(Guid.CreateVersion7(), user.Id, AccountEmailKind.SignUp,
            RequestedAt: changes.Now), cancellationToken);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.ConfirmationResent, null, cancellationToken);
        await changes.SaveAsync(cancellationToken);
    }
}

public sealed record ChangeUserRole(Guid ActorId, Guid UserId, string Role) : IQuery<AdminUserDto>;

public sealed class ChangeUserRoleHandler(AdminUserChanges changes, IAdminUserRepository repository)
    : IQueryHandler<ChangeUserRole, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(ChangeUserRole command, CancellationToken cancellationToken)
    {
        // The validator has checked the name; Parse gives the stored spelling.
        var roleName = UserRoleDictionary.Parse(command.Role) ?? throw new ArgumentException("Unknown role", nameof(command));
        AdminUserChanges.EnsureNotSelf(command.ActorId, command.UserId);
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        var from = user.Role.Name;
        if (from == roleName)
        {
            return await changes.GetDetailsAsync(user.Id, cancellationToken);
        }

        if (roleName != UserRoleDictionary.Administrator)
        {
            await changes.EnsureAnotherAdministratorAsync(user, cancellationToken);
        }

        user.ChangeRole(await repository.GetRoleAsync(roleName, cancellationToken), changes.Now);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.RoleChanged, new { from, to = roleName }, cancellationToken);
        await changes.PublishAccessChangedAsync(user, cancellationToken);
        await changes.SendNoticeAsync(user, AccountNoticeKind.RoleChanged, cancellationToken);
        await changes.SaveAsync(cancellationToken);
        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}

/// <summary>"Dostęp do modułów": the full list of modules taken away from the user.</summary>
public sealed record SetUserModules(Guid ActorId, Guid UserId, IReadOnlyList<string> DeniedModules) : IQuery<AdminUserDto>;

public sealed class SetUserModulesHandler(AdminUserChanges changes) : IQueryHandler<SetUserModules, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(SetUserModules command, CancellationToken cancellationToken)
    {
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        var wanted = command.DeniedModules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var current = user.DeniedModules.Select(m => m.Module).Order(StringComparer.Ordinal).ToList();
        if (wanted.SequenceEqual(current))
        {
            return await changes.GetDetailsAsync(user.Id, cancellationToken);
        }

        user.SetDeniedModules(wanted, changes.Now);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.ModulesChanged, new { denied = wanted }, cancellationToken);
        await changes.PublishAccessChangedAsync(user, cancellationToken);
        await changes.SaveAsync(cancellationToken);
        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}

public sealed record BlockUser(Guid ActorId, Guid UserId, DateTime? Until, string? Reason, bool ShowReason) : IQuery<AdminUserDto>;

public sealed class BlockUserHandler(
    AdminUserChanges changes,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    ITwoFactorDisableRepository? disableRequests = null) : IQueryHandler<BlockUser, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(BlockUser command, CancellationToken cancellationToken)
    {
        AdminUserChanges.EnsureNotSelf(command.ActorId, command.UserId);
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        await changes.EnsureAnotherAdministratorAsync(user, cancellationToken);

        user.Block(command.Until?.ToUniversalTime(), command.Reason, command.ShowReason, command.ActorId, changes.Now);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.Blocked,
            new { until = user.BlockedUntil, reason = user.BlockReason, showReason = user.ShowBlockReason }, cancellationToken);
        await changes.PublishAccessChangedAsync(user, cancellationToken);
        await changes.PublishSuspendedAsync(user, true, cancellationToken);
        await changes.SendNoticeAsync(user, AccountNoticeKind.Blocked, cancellationToken);
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await changes.SaveAsync(ct);
            await refreshTokens.RevokeAllForUserAsync(user.Id, changes.Now, ct);
            // D1 (W2): a blocked account cannot have a waiting request to switch two-step verification off.
            if (disableRequests is not null)
            {
                await disableRequests.CancelPendingAsync(user.Id, TwoFactorDisableRequest.Reasons.AccountChanged, changes.Now, ct);
            }
        }, cancellationToken);
        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}

/// <summary>Lifts a block. Idempotent: an account without a block (or with an expired one) is returned as it is.</summary>
public sealed record UnblockUser(Guid ActorId, Guid UserId) : IQuery<AdminUserDto>;

public sealed class UnblockUserHandler(AdminUserChanges changes) : IQueryHandler<UnblockUser, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(UnblockUser command, CancellationToken cancellationToken)
    {
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        if (user.BlockedAt is null)
        {
            return await changes.GetDetailsAsync(user.Id, cancellationToken);
        }

        var wasBlocked = user.IsBlockedAt(changes.Now);
        user.Unblock(changes.Now);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.Unblocked, null, cancellationToken);
        await changes.PublishAccessChangedAsync(user, cancellationToken);
        await changes.PublishSuspendedAsync(user, false, cancellationToken);
        if (wasBlocked)
        {
            await changes.SendNoticeAsync(user, AccountNoticeKind.Unblocked, cancellationToken);
        }

        await changes.SaveAsync(cancellationToken);
        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}

/// <summary>
/// Soft deletion (decision D3): the account disappears from sign-in and lists at once, its sessions stop working, and
/// the data is removed for good after the retention unless an administrator restores it. Idempotent.
/// </summary>
public sealed record DeleteUser(Guid ActorId, Guid UserId) : ICommand;

public sealed class DeleteUserHandler(
    AdminUserChanges changes,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    ITwoFactorDisableRepository? disableRequests = null) : ICommandHandler<DeleteUser>
{
    public async Task HandleAsync(DeleteUser command, CancellationToken cancellationToken)
    {
        AdminUserChanges.EnsureNotSelf(command.ActorId, command.UserId);
        var user = await changes.LoadAsync(command.UserId, cancellationToken);
        if (user.IsDeleted)
        {
            return;
        }

        await changes.EnsureAnotherAdministratorAsync(user, cancellationToken);
        user.MarkDeleted(command.ActorId, changes.Now);
        await changes.AuditAsync(user.Id, command.ActorId, AuditActions.Deleted, null, cancellationToken);
        await changes.PublishAccessChangedAsync(user, cancellationToken);
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await changes.SaveAsync(ct);
            await refreshTokens.RevokeAllForUserAsync(user.Id, changes.Now, ct);
            if (disableRequests is not null)
            {
                await disableRequests.CancelPendingAsync(user.Id, TwoFactorDisableRequest.Reasons.AccountChanged, changes.Now, ct);
            }
        }, cancellationToken);
    }
}

/// <summary>Brings back a deleted account within the retention. Idempotent.</summary>
public sealed record RestoreUser(Guid ActorId, Guid UserId) : IQuery<AdminUserDto>;

public sealed class RestoreUserHandler(AdminUserChanges changes) : IQueryHandler<RestoreUser, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(RestoreUser command, CancellationToken cancellationToken)
    {
        var user = await changes.LoadAsync(command.UserId, cancellationToken);
        if (user.IsDeleted)
        {
            user.Restore();
            await changes.AuditAsync(user.Id, command.ActorId, AuditActions.Restored, null, cancellationToken);
            await changes.SaveAsync(cancellationToken);
        }

        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}

/// <summary>
/// "Wyłącz 2FA" (docs/ARCHITECTURE.md § 3.2 D-U5): the user lost the phone and the recovery codes and proved who they are
/// outside the app. Idempotent; written to the audit log; the user gets "Weryfikacja dwuetapowa wyłączona".
/// </summary>
public sealed record DisableUserTwoFactor(Guid ActorId, Guid UserId) : IQuery<AdminUserDto>;

public sealed class DisableUserTwoFactorHandler(AdminUserChanges changes, IUserSessionRepository sessions) : IQueryHandler<DisableUserTwoFactor, AdminUserDto>
{
    public async Task<AdminUserDto> HandleAsync(DisableUserTwoFactor command, CancellationToken cancellationToken)
    {
        var user = await changes.LoadActiveAsync(command.UserId, cancellationToken);
        if (user.IsTwoFactorEnabled)
        {
            user.DisableTwoFactor();
            await changes.AuditAsync(user.Id, command.ActorId, AuditActions.TwoFactorDisabled, null, cancellationToken);
            await changes.SendNoticeAsync(user, AccountNoticeKind.TwoFactorDisabled, cancellationToken);
            await changes.SaveAsync(cancellationToken);
        }

        // D1: whoever disables two-step verification for the user also takes the browser trust away (idempotent, also on repeat).
        await sessions.ClearTrustAsync(user.Id, cancellationToken);
        return await changes.GetDetailsAsync(user.Id, cancellationToken);
    }
}
