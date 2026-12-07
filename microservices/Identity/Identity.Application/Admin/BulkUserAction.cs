using System.Globalization;
using Identity.Core.DTO;
using Identity.Core.Resources;
using Shared.Core.Abstractions;
using Shared.Core.Exceptions;

namespace Identity.Application.Admin;

/// <summary>
/// One action for many accounts ("Potwierdź wszystkie", the bulk bar). Each account is handled as if alone, with the same
/// safeguards; a refused account does not stop the others and is reported with its error code.
/// </summary>
public sealed record BulkUserAction(Guid ActorId, string Action, IReadOnlyList<Guid> Ids, BlockUserRequest? Block) : IQuery<BulkResultDto>;

public sealed class BulkUserActionHandler(
    ICommandHandler<ConfirmUserEmail> confirm,
    IQueryHandler<BlockUser, AdminUserDto> block,
    IQueryHandler<UnblockUser, AdminUserDto> unblock,
    ICommandHandler<DeleteUser> delete,
    IQueryHandler<RestoreUser, AdminUserDto> restore) : IQueryHandler<BulkUserAction, BulkResultDto>
{
    public const int MaxIds = 100;

    public async Task<BulkResultDto> HandleAsync(BulkUserAction command, CancellationToken cancellationToken)
    {
        var succeeded = new List<Guid>();
        var failed = new List<BulkFailureDto>();
        foreach (var id in command.Ids.Distinct())
        {
            try
            {
                await RunAsync(command, id, cancellationToken);
                succeeded.Add(id);
            }
            catch (CustomException exception)
            {
                failed.Add(new BulkFailureDto(id, exception.Code, Reason(exception)));
            }
        }

        return new BulkResultDto(succeeded, failed);
    }

    private Task RunAsync(BulkUserAction command, Guid id, CancellationToken cancellationToken) => command.Action switch
    {
        BulkActions.ConfirmEmail => confirm.HandleAsync(new ConfirmUserEmail(command.ActorId, id), cancellationToken),
        BulkActions.Block when command.Block is { } b =>
            block.HandleAsync(new BlockUser(command.ActorId, id, b.Until, b.Reason, b.ShowReason), cancellationToken),
        BulkActions.Unblock => unblock.HandleAsync(new UnblockUser(command.ActorId, id), cancellationToken),
        BulkActions.Delete => delete.HandleAsync(new DeleteUser(command.ActorId, id), cancellationToken),
        BulkActions.Restore => restore.HandleAsync(new RestoreUser(command.ActorId, id), cancellationToken),
        // The validator rejects anything else before the handler runs.
        _ => throw new ArgumentException($"Unknown bulk action '{command.Action}'", nameof(command)),
    };

    /// <summary>The same translated text the error response would carry, in the request language.</summary>
    private static string Reason(CustomException exception)
    {
        var text = IdentityMessages.ResourceManager.GetString(exception.MessageKey, CultureInfo.CurrentUICulture);
        return text is null ? exception.Message : string.Format(CultureInfo.CurrentCulture, text, exception.MessageArgs);
    }
}
