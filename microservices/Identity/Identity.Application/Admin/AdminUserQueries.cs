using System.Globalization;
using System.Text;
using System.Text.Json;
using Identity.Application.Mapping;
using Identity.Core.Admin;
using Identity.Core.Configuration;
using Identity.Core.Dictionary;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;
using Shared.Core.Access;

namespace Identity.Application.Admin;

/// <summary>Users list ("Użytkownicy"): search, status tab, role filter, newest first.</summary>
public sealed record ListAdminUsers(string? Query, string? Status, string? Role, string? Cursor, int? Limit) : IQuery<AdminUserPageDto>;

public sealed class ListAdminUsersHandler(
    IAdminUserRepository repository,
    TimeProvider timeProvider,
    IOptions<AdministrationConfiguration> options) : IQueryHandler<ListAdminUsers, AdminUserPageDto>
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    public async Task<AdminUserPageDto> HandleAsync(ListAdminUsers query, CancellationToken cancellationToken)
    {
        var filter = AdminUserFilters.Parse(query.Query, query.Status, query.Role);
        var after = AdminCursor.Decode(query.Cursor) is { } cursor ? new AdminUserCursor(cursor.At, cursor.Id) : null;
        var page = await repository.GetPageAsync(filter, after, AdminCursor.Limit(query.Limit, DefaultLimit, MaxLimit),
            timeProvider.GetUtcNow().UtcDateTime, options.Value.DeletedAccountRetention, cancellationToken);

        var last = page.Items.LastOrDefault();
        return new AdminUserPageDto(page.Items, page.HasMore && last is not null ? AdminCursor.Encode(last.CreatedAt, last.Id) : null,
            page.Total, page.Counts);
    }
}

public sealed record GetAdminUser(Guid UserId) : IQuery<AdminUserDto>;

public sealed class GetAdminUserHandler(AdminUserChanges changes) : IQueryHandler<GetAdminUser, AdminUserDto>
{
    public Task<AdminUserDto> HandleAsync(GetAdminUser query, CancellationToken cancellationToken) =>
        changes.GetDetailsAsync(query.UserId, cancellationToken);
}

/// <summary>CSV of the filtered list (decision D5), UTF-8 with BOM so spreadsheets read Polish letters.</summary>
public sealed record ExportAdminUsers(string? Query, string? Status, string? Role) : IQuery<byte[]>;

public sealed class ExportAdminUsersHandler(
    IAdminUserRepository repository,
    TimeProvider timeProvider,
    IOptions<AdministrationConfiguration> options) : IQueryHandler<ExportAdminUsers, byte[]>
{
    public const int MaxRows = 10_000;

    public async Task<byte[]> HandleAsync(ExportAdminUsers query, CancellationToken cancellationToken)
    {
        var users = await repository.GetAllAsync(AdminUserFilters.Parse(query.Query, query.Status, query.Role), MaxRows,
            timeProvider.GetUtcNow().UtcDateTime, options.Value.DeletedAccountRetention, cancellationToken);

        var csv = new StringBuilder("id,email,name,surname,role,status,deniedModules,createdAt,lastSeenAt,deletedAt\r\n");
        foreach (var u in users)
        {
            csv.AppendJoin(',',
                u.Id.ToString(), Cell(u.Email), Cell(u.Name), Cell(u.Surname), u.Role, u.Status,
                Cell(string.Join(' ', u.DeniedModules)), Time(u.CreatedAt), Time(u.LastSeenAt), Time(u.DeletedAt));
            csv.Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>Quoted; a leading = + - @ is neutralized so a spreadsheet does not run a name as a formula.</summary>
    public static string Cell(string value)
    {
        var safe = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return $"\"{safe.Replace("\"", "\"\"")}\"";
    }

    private static string Time(DateTime? value) => value?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>Change history ("Historia zmian"), newest first; account creation and e-mail confirmation come from the account itself.</summary>
public sealed record GetUserAudit(Guid UserId, string? Cursor, int? Limit) : IQuery<AuditPageDto>;

public sealed class GetUserAuditHandler(IAdminUserRepository repository, AdminUserChanges changes)
    : IQueryHandler<GetUserAudit, AuditPageDto>
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    public async Task<AuditPageDto> HandleAsync(GetUserAudit query, CancellationToken cancellationToken)
    {
        var user = await changes.GetDetailsAsync(query.UserId, cancellationToken);
        var limit = AdminCursor.Limit(query.Limit, DefaultLimit, MaxLimit);
        var cursor = AdminCursor.Decode(query.Cursor);

        var stored = await repository.GetAuditAsync(query.UserId, cursor?.At, cursor?.Id, limit + 1, cancellationToken);
        var entries = stored.Select(ToDto).ToList();

        // Events of the user's own (sign-up, confirmation from the e-mail) are not written to the audit table:
        // they are read from the account, with the account id as a stable entry id.
        var derived = new List<AuditEntryDto> { new(DerivedId(user.Id, 1), AuditActions.AccountCreated, null, null, user.CreatedAt) };
        if (user.EmailConfirmedAt is { } confirmedAt
            && await repository.GetLastAuditAtAsync(user.Id, AuditActions.EmailConfirmedByAdmin, cancellationToken) is null)
        {
            derived.Add(new AuditEntryDto(DerivedId(user.Id, 2), AuditActions.EmailConfirmed, null, null, confirmedAt));
        }

        entries.AddRange(derived.Where(d => cursor is null || IsBefore(d, cursor.Value)));
        var ordered = entries.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).ToList();
        var page = ordered.Take(limit).ToList();
        var next = ordered.Count > limit ? AdminCursor.Encode(page[^1].At, page[^1].Id) : null;
        return new AuditPageDto(page, next);
    }

    private static bool IsBefore(AuditEntryDto entry, (DateTime At, Guid Id) cursor) =>
        entry.At < cursor.At || (entry.At == cursor.At && entry.Id.CompareTo(cursor.Id) < 0);

    private static Guid DerivedId(Guid userId, byte kind)
    {
        var bytes = userId.ToByteArray();
        bytes[15] ^= kind;
        return new Guid(bytes);
    }

    private static AuditEntryDto ToDto(AdminAuditEntry entry) => new(
        entry.Id,
        entry.Action,
        entry.DetailsJson is null ? null : JsonSerializer.Deserialize<JsonElement>(entry.DetailsJson),
        entry.ActorId is { } actorId ? new ActorDto(actorId, entry.ActorName ?? string.Empty) : null,
        entry.At);
}

/// <summary>Access changes since a time, for services starting up (decision D2).</summary>
public sealed record GetAccessChanges(DateTime Since) : IQuery<IReadOnlyList<UserAccessChanged>>;

public sealed class GetAccessChangesHandler(IAdminUserRepository repository)
    : IQueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>>
{
    public Task<IReadOnlyList<UserAccessChanged>> HandleAsync(GetAccessChanges query, CancellationToken cancellationToken) =>
        repository.GetAccessChangesSinceAsync(query.Since, cancellationToken);
}

/// <summary>Users for another service by ids (at most 500); missing and deleted ones are left out.</summary>
public sealed record GetInternalUsers(IReadOnlyList<Guid> Ids) : IQuery<InternalUsersDto>;

public sealed class GetInternalUsersHandler(IUserIdentityRepository repository) : IQueryHandler<GetInternalUsers, InternalUsersDto>
{
    public const int MaxIds = 500;

    public async Task<InternalUsersDto> HandleAsync(GetInternalUsers query, CancellationToken cancellationToken) =>
        new(await repository.GetInternalUsersAsync(query.Ids.Distinct().Take(MaxIds).ToList(), cancellationToken));
}

internal static class AdminUserFilters
{
    public static AdminUserQuery Parse(string? text, string? status, string? role)
    {
        AdminUserStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            parsedStatus = AdminUserStatusValues.Parse(status) ?? throw new InvalidAdminFilterException("status", status);
        }

        string? parsedRole = null;
        if (!string.IsNullOrWhiteSpace(role))
        {
            parsedRole = UserRoleDictionary.Parse(role) ?? throw new InvalidAdminFilterException("role", role);
        }

        return new AdminUserQuery(string.IsNullOrWhiteSpace(text) ? null : text.Trim(), parsedStatus, parsedRole);
    }
}
