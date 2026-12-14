using Grpc.Core;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;

namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>Reads the recipient from Identity over internal gRPC.</summary>
internal sealed class IdentityRecipientDirectory(IdentityRpc.IdentityRpcClient client, InternalCallOptions callOptions) : IRecipientDirectory
{
    public async Task<Recipient?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            var user = await callOptions.InvokeAsync(() => client.GetUserAsync(new UserRequest { Id = userId.ToString() },
                callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
            return new Recipient(user.Email, user.Name, user.Language.Length == 0 ? "pl" : user.Language, user.EmailConfirmed);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }
}
