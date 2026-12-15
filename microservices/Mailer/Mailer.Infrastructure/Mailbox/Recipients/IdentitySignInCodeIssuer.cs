using InternalClient.Grpc.Identity;
using InternalClient.Tokens;

namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>Asks Identity over internal gRPC; the reply is not logged.</summary>
internal sealed class IdentitySignInCodeIssuer(SignInCodeIssuerRpc.SignInCodeIssuerRpcClient client, SignInCodeIssuerCallOptions callOptions)
    : ISignInCodeIssuer
{
    public async Task<IssuedSignInCode?> IssueAsync(Guid? userId, Guid requestId, CancellationToken cancellationToken)
    {
        var request = new IssueSignInCodeRequest { UserId = userId?.ToString() ?? "", RequestId = requestId.ToString() };
        var reply = await callOptions.InvokeAsync(() => client.IssueSignInCodeAsync(request, callOptions.CreateHeaders(),
            callOptions.Deadline, cancellationToken).ResponseAsync);
        return reply.Code.Length == 0 || reply.Email.Length == 0 || reply.ExpiresAt is null
            ? null
            : new IssuedSignInCode(reply.Code, reply.Email, reply.Language.Length == 0 ? "pl" : reply.Language, reply.ExpiresAt.ToDateTime());
    }
}
