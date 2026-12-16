using System.Text.Json;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Shared.Core.Access;

namespace Identity.Application.Admin;

/// <summary>
/// What every administrator action on an account shares: loading it, the safeguards (not yourself, not the last
/// administrator), the audit entry, the access-changed event (decision D2) and the notice e-mail (D4). Everything
/// published here goes through the outbox and is saved with the change by <see cref="SaveAsync"/>.
/// </summary>
public sealed class AdminUserChanges(
    IAdminUserRepository repository,
    IMessagePublisher publisher,
    TimeProvider timeProvider,
    IOptions<AdministrationConfiguration> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<Guid, string?> _actorEmails = [];

    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<_Identity> LoadAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetForUpdateAsync(id, cancellationToken) ?? throw new AdminUserNotFoundException(id);

    /// <summary>Loads an account that is not deleted (everything but restoring needs one).</summary>
    public async Task<_Identity> LoadActiveAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await LoadAsync(id, cancellationToken);
        return user.IsDeleted ? throw new UserDeletedException() : user;
    }

    /// <summary>
    /// <see cref="LoadActiveAsync"/> with the account row locked until the end of the transaction (call it inside one): the
    /// state checked afterwards is the state that is changed.
    /// </summary>
    public async Task<_Identity> LoadActiveLockedAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await repository.GetForUpdateLockedAsync(id, cancellationToken) ?? throw new AdminUserNotFoundException(id);
        return user.IsDeleted ? throw new UserDeletedException() : user;
    }

    public static void EnsureNotSelf(Guid actorId, Guid targetId)
    {
        if (actorId == targetId)
        {
            throw new CannotModifyYourselfException();
        }
    }

    /// <summary>Throws when <paramref name="target"/> is the only administrator who can still act.</summary>
    public async Task EnsureAnotherAdministratorAsync(_Identity target, CancellationToken cancellationToken)
    {
        var now = Now;
        if (target.IsActiveAdministratorAt(now)
            && await repository.CountActiveAdministratorsAsync(target.Id, now, cancellationToken) == 0)
        {
            throw new LastAdministratorException();
        }
    }

    /// <param name="details">Serialized as camelCase JSON; null for none.</param>
    public async Task AuditAsync(Guid targetId, Guid? actorId, string action, object? details, CancellationToken cancellationToken)
    {
        string? actorEmail = null;
        if (actorId is { } id && !_actorEmails.TryGetValue(id, out actorEmail))
        {
            actorEmail = await repository.GetEmailAsync(id, cancellationToken);
            _actorEmails[id] = actorEmail;
        }

        repository.AddAudit(new AdminAuditEntry(targetId, actorId, actorEmail, action,
            details is null ? null : JsonSerializer.Serialize(details, JsonOptions), Now));
    }

    /// <summary>Tells every service to refuse the user's older tokens.</summary>
    public Task PublishAccessChangedAsync(_Identity user, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new UserAccessChanged(user.Id, user.AccessStamp, user.AccessChangedAt ?? Now), cancellationToken);

    /// <summary>
    /// Tells other services to close (or open again) what the user shares (guest pages of photo collections). An account
    /// that is also deactivated stays closed: "resumed" is not sent for it.
    /// </summary>
    public Task PublishSuspendedAsync(_Identity user, bool suspended, CancellationToken cancellationToken) =>
        suspended || !user.IsDeactivated
            ? publisher.PublishAsync(new Identity.Contracts.UserAccountSuspended(user.Id, suspended, Now), cancellationToken)
            : Task.CompletedTask;

    public Task SendNoticeAsync(_Identity user, AccountNoticeKind kind, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new AccountNoticeEmail(
            Guid.CreateVersion7(),
            user.Email,
            kind,
            BlockedUntil: kind == AccountNoticeKind.Blocked ? user.BlockedUntil : null,
            Reason: kind == AccountNoticeKind.Blocked && user.ShowBlockReason ? user.BlockReason : null,
            Role: kind == AccountNoticeKind.RoleChanged ? user.Role.Name : null,
            Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage)), cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => repository.SaveChangesAsync(cancellationToken);

    public async Task<AdminUserDto> GetDetailsAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetDetailsAsync(id, Now, options.Value.DeletedAccountRetention, cancellationToken)
        ?? throw new AdminUserNotFoundException(id);
}
