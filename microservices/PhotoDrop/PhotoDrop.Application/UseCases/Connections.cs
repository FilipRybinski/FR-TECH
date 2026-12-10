using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.Mapping;
using PhotoDrop.Application.Services;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Application.UseCases;

// ---- providers and OAuth (§ 4.3, § 5.1)

/// <summary>Clouds turned on in configuration; the wizard shows only these (no "Wkrótce").</summary>
public sealed record GetProviders : IQuery<IReadOnlyList<ProviderDto>>;

public sealed class GetProvidersHandler(IStorageProviders providers, IOptions<PhotoDropConfiguration> options)
    : IQueryHandler<GetProviders, IReadOnlyList<ProviderDto>>
{
    public Task<IReadOnlyList<ProviderDto>> HandleAsync(GetProviders query, CancellationToken cancellationToken)
    {
        var configured = options.Value.Providers;
        IReadOnlyList<ProviderDto> result = providers.Enabled
            .Select(p => new ProviderDto(p.Key.ToValue(), ProviderNames.Name(p.Key), true, configured.Google.FreeQuotaHint))
            .ToList();
        return Task.FromResult(result);
    }
}

public static class ProviderNames
{
    public static string Name(StorageProviderKey key) => key switch
    {
        StorageProviderKey.Google => "Dysk Google",
        _ => "Unavailable",
    };

    public static StorageProviderKey ParseEnabled(IStorageProviders providers, string provider) =>
        EnumValues.TryParseProvider(provider, out var key) && providers.Find(key) is not null
            ? key
            : throw new ProviderDisabledException();
}

public sealed record StartConnection(Guid UserId, string Provider, string? ReturnTo, Guid? EventId) : IQuery<AuthorizationUrlDto>;

public sealed class StartConnectionHandler(
    IStorageProviders providers,
    OAuthFlow flow,
    IPhotoEventRepository events,
    IOptions<PhotoDropConfiguration> options) : IQueryHandler<StartConnection, AuthorizationUrlDto>
{
    public async Task<AuthorizationUrlDto> HandleAsync(StartConnection command, CancellationToken cancellationToken)
    {
        var key = ProviderNames.ParseEnabled(providers, command.Provider);
        if (command.EventId is { } eventId && await events.GetOwnedAsync(command.UserId, eventId, cancellationToken) is null)
        {
            throw new EventNotFoundException();
        }

        var returnTo = command.ReturnTo is { } requested && OAuthFlow.IsAllowedReturnTo(requested) ? requested : OAuthFlow.DefaultReturnTo;
        var (state, challenge) = await flow.BeginAsync(command.UserId, key, returnTo, command.EventId, cancellationToken);
        var provider = providers.Find(key) ?? throw new ProviderDisabledException();
        var url = provider.BuildAuthorizationUrl(state, challenge, CallbackUrl(options.Value, key));
        return new AuthorizationUrlDto(url);
    }

    public static string CallbackUrl(PhotoDropConfiguration configuration, StorageProviderKey key) =>
        $"{configuration.PublicBaseUrl.TrimEnd('/')}/PhotoDrop/connections/{key.ToValue()}/callback";
}

/// <summary>
/// Return from the consent screen. Always answers with a frontend path to redirect to: <c>returnTo?pendingConnectionId=…</c>
/// or <c>returnTo?error=SCOPE_MISMATCH|ACCESS_DENIED|ADMIN_CONSENT_REQUIRED|OAUTH_FAILED</c>.
/// </summary>
public sealed record CompleteConnection(string Provider, string? Code, string? State, string? Error, Guid? SignedInUserId)
    : IQuery<string>;

public sealed class CompleteConnectionHandler(
    IStorageProviders providers,
    OAuthFlow flow,
    ITokenProtector protector,
    IPendingConnectionRepository connections,
    IOptions<PhotoDropConfiguration> options,
    TimeProvider timeProvider,
    ILogger<CompleteConnectionHandler> logger) : IQueryHandler<CompleteConnection, string>
{
    public async Task<string> HandleAsync(CompleteConnection command, CancellationToken cancellationToken)
    {
        var state = await flow.TakeAsync(command.State, cancellationToken);
        if (state is null || !EnumValues.TryParseProvider(command.Provider, out var key) || key != state.Provider
            || (command.SignedInUserId is { } signedIn && signedIn != state.UserId))
        {
            return WithQuery(OAuthFlow.DefaultReturnTo, "error", "OAUTH_FAILED");
        }

        if (command.Error is { } error)
        {
            // Workspace / Entra administrators blocking the app come back as admin_policy_enforced or consent_required.
            var code = error switch
            {
                "access_denied" => "ACCESS_DENIED",
                "admin_policy_enforced" or "consent_required" or "admin_consent_required" => "ADMIN_CONSENT_REQUIRED",
                _ => "OAUTH_FAILED",
            };
            return WithQuery(state.ReturnTo, "error", code);
        }

        var provider = providers.FindAny(key);
        if (provider is null || string.IsNullOrEmpty(command.Code))
        {
            return WithQuery(state.ReturnTo, "error", "OAUTH_FAILED");
        }

        OAuthGrant grant;
        try
        {
            grant = await provider.ExchangeCodeAsync(command.Code, state.CodeVerifier,
                StartConnectionHandler.CallbackUrl(options.Value, key), cancellationToken);
        }
        catch (StorageException exception)
        {
            logger.LogWarning("OAuth code exchange with {Provider} failed ({Kind})", key, exception.Kind);
            return WithQuery(state.ReturnTo, "error",
                exception.Kind is StorageErrorKind.AdminPolicy or StorageErrorKind.AdminConsentRequired ? "ADMIN_CONSENT_REQUIRED" : "OAUTH_FAILED");
        }

        if (!provider.ScopesAreMinimal(grant.GrantedScopes))
        {
            // A broader grant than drive.file / AppFolder is refused and given back at once.
            logger.LogWarning("OAuth grant of {Provider} refused: scopes differ from the minimal ones", key);
            try
            {
                await provider.RevokeAsync(grant.RefreshToken, cancellationToken);
            }
            catch (StorageException)
            {
                // Best effort: the token is not stored anyway.
            }

            return WithQuery(state.ReturnTo, "error", "SCOPE_MISMATCH");
        }

        var (ciphertext, keyId) = protector.Protect(grant.RefreshToken);
        var connection = new PendingConnection(state.UserId, key, grant.AccountEmail, grant.AccountSubject, ciphertext, keyId,
            string.Join(' ', grant.GrantedScopes), state.EventId, timeProvider.GetUtcNow().UtcDateTime);
        connections.Add(connection);
        await connections.SaveChangesAsync(cancellationToken);
        return WithQuery(state.ReturnTo, "pendingConnectionId", connection.Id.ToString());
    }

    private static string WithQuery(string path, string name, string value) =>
        $"{path}{(path.Contains('?') ? '&' : '?')}{name}={Uri.EscapeDataString(value)}";
}

// ---- wizard connection

public sealed record GetPendingConnection(Guid UserId, Guid Id) : IQuery<PendingConnectionDto>;

public sealed class GetPendingConnectionHandler(PendingConnections pending) : IQueryHandler<GetPendingConnection, PendingConnectionDto>
{
    public async Task<PendingConnectionDto> HandleAsync(GetPendingConnection query, CancellationToken cancellationToken) =>
        (await pending.GetAsync(query.UserId, query.Id, cancellationToken)).ToDto();
}

public sealed record ChooseFolder(Guid UserId, Guid Id, string Mode, string? FolderId, string Name) : IQuery<PendingConnectionDto>;

public sealed class ChooseFolderHandler(PendingConnections pending, IPendingConnectionRepository repository, StorageAccess access)
    : IQueryHandler<ChooseFolder, PendingConnectionDto>
{
    public async Task<PendingConnectionDto> HandleAsync(ChooseFolder command, CancellationToken cancellationToken)
    {
        var connection = await pending.GetAsync(command.UserId, command.Id, cancellationToken);
        if (command.Mode == FolderModes.Existing)
        {
            // Only a folder FR-TECH created can be chosen: the list comes from the cloud, not from the client.
            var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(connection, cancellationToken));
            var folders = await StorageCalls.RunAsync(() =>
                access.Provider(connection.Provider).ListOwnFoldersAsync(token, cancellationToken));
            var folder = folders.FirstOrDefault(f => f.Id == command.FolderId) ?? throw new StorageOperationException("FOLDER_FAILED");
            connection.ChooseFolder(folder.Id, folder.Name, folder.WebUrl);
        }
        else
        {
            connection.ChooseFolder(null, command.Name.Trim(), null);
        }

        await repository.SaveChangesAsync(cancellationToken);
        return connection.ToDto();
    }
}

public static class FolderModes
{
    public const string New = "new";
    public const string Existing = "existing";
}

public sealed record ListOwnFolders(Guid UserId, Guid Id) : IQuery<IReadOnlyList<OwnFolderDto>>;

public sealed class ListOwnFoldersHandler(PendingConnections pending, IPendingConnectionRepository repository, StorageAccess access)
    : IQueryHandler<ListOwnFolders, IReadOnlyList<OwnFolderDto>>
{
    public async Task<IReadOnlyList<OwnFolderDto>> HandleAsync(ListOwnFolders query, CancellationToken cancellationToken)
    {
        var connection = await pending.GetAsync(query.UserId, query.Id, cancellationToken);
        var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(connection, cancellationToken));
        var folders = await StorageCalls.RunAsync(() => access.Provider(connection.Provider).ListOwnFoldersAsync(token, cancellationToken));
        await repository.SaveChangesAsync(cancellationToken);
        return folders.Select(f => new OwnFolderDto(f.Id, f.Name, f.CreatedAt)).ToList();
    }
}

public sealed record GetQuota(Guid UserId, Guid Id) : IQuery<QuotaDto>;

public sealed class GetQuotaHandler(PendingConnections pending, IPendingConnectionRepository repository, StorageAccess access)
    : IQueryHandler<GetQuota, QuotaDto>
{
    public async Task<QuotaDto> HandleAsync(GetQuota query, CancellationToken cancellationToken)
    {
        var connection = await pending.GetAsync(query.UserId, query.Id, cancellationToken);
        var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(connection, cancellationToken));
        var quota = await StorageCalls.RunAsync(() => access.Provider(connection.Provider).GetQuotaAsync(token, cancellationToken));
        await repository.SaveChangesAsync(cancellationToken);
        return new QuotaDto(quota.UsedBytes, quota.LimitBytes);
    }
}

/// <summary>Leaving the wizard or choosing another cloud: the token is deleted (and revoked by the rule).</summary>
public sealed record DeletePendingConnection(Guid UserId, Guid Id) : ICommand;

public sealed class DeletePendingConnectionHandler(
    IPendingConnectionRepository repository,
    TokenRevoker revoker) : ICommandHandler<DeletePendingConnection>
{
    public async Task HandleAsync(DeletePendingConnection command, CancellationToken cancellationToken)
    {
        var connection = await repository.GetOwnedAsync(command.UserId, command.Id, cancellationToken);
        if (connection is null)
        {
            return;
        }

        await revoker.RevokeAsync(command.UserId, connection, null, connection.Id, cancellationToken);
        repository.Remove(connection);
        await repository.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Loads a wizard connection of the owner that has not expired.</summary>
public sealed class PendingConnections(IPendingConnectionRepository repository, TimeProvider timeProvider)
{
    public async Task<PendingConnection> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var connection = await repository.GetOwnedAsync(userId, id, cancellationToken);
        if (connection is null || connection.IsExpiredAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new ConnectionNotFoundException();
        }

        return connection;
    }
}

/// <summary>Turns cloud failures of organizer actions into <c>{ code, reason }</c> answers.</summary>
public static class StorageCalls
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (StorageException exception)
        {
            throw new StorageOperationException(CodeOf(exception.Kind));
        }
    }

    public static async Task RunAsync(Func<Task> call) => await RunAsync(async () => { await call(); return true; });

    public static string CodeOf(StorageErrorKind kind) => kind switch
    {
        StorageErrorKind.TokenInvalid => "TOKEN_INVALID",
        StorageErrorKind.ScopeMismatch => "SCOPE_MISMATCH",
        StorageErrorKind.AdminPolicy or StorageErrorKind.AdminConsentRequired => "ADMIN_POLICY",
        StorageErrorKind.StorageFull => "STORAGE_FULL",
        StorageErrorKind.NotFound => "FOLDER_FAILED",
        _ => "STORAGE_FAILED",
    };
}
