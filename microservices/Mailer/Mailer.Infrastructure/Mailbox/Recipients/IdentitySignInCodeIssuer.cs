using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;

namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>Asks Identity over internal gRPC; the reply is not logged.</summary>
internal sealed class IdentitySignInCodeIssuer(IdentityRpc.IdentityRpcClient client, InternalCallOptions callOptions) : ISignInCodeIssuer
{
    public async Task<IssuedSignInCode?> IssueAsync(Guid userId, Guid requestId, string email, DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        var request = new IssueSignInCodeRequest
        {
            UserId = userId.ToString(),
            RequestId = requestId.ToString(),
            Email = email,
            ExpiresAt = Timestamp.FromDateTime(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc)),
        };
        var reply = await callOptions.InvokeAsync(() => client.IssueSignInCodeAsync(request, callOptions.CreateHeaders(),
            callOptions.Deadline, cancellationToken).ResponseAsync);
        return reply.Code.Length == 0 ? null : new IssuedSignInCode(reply.Code, reply.Language.Length == 0 ? "pl" : reply.Language);
    }
}
