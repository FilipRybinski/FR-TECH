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

    /// <summary>The pages the links of the delayed switch-off may point to; Identity's answer is checked, never trusted.</summary>
    private static readonly string[] DisableLinkPaths = ["/disable-two-factor", "/not-me"];

    public async Task<IssuedDisableLink?> IssueTwoFactorDisableLinkAsync(Guid messageId, CancellationToken cancellationToken)
    {
        var request = new IssueTwoFactorDisableLinkRequest { RequestId = messageId.ToString() };
        var reply = await callOptions.InvokeAsync(() => client.IssueTwoFactorDisableLinkAsync(request, callOptions.CreateHeaders(),
            callOptions.Deadline, cancellationToken).ResponseAsync);
        if (reply.Url.Length == 0) return null;

        if (!Uri.TryCreate(reply.Url, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && !(url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
            || !DisableLinkPaths.Contains(url.AbsolutePath) || url.Query.Length != 0 || url.UserInfo.Length != 0
            || !url.Fragment.StartsWith("#token=", StringComparison.Ordinal) || url.Fragment.Length != 50
            || reply.Email.Length == 0 || reply.ExpiresAt is null)
        {
            throw new InvalidOperationException("Identity returned an invalid two-step switch-off delivery.");
        }

        return new IssuedDisableLink(url, reply.Email, reply.Language.Length == 0 ? "pl" : reply.Language, reply.ExpiresAt.ToDateTime());
    }

    public async Task<IssuedRegistrationLink?> IssueSignUpLinkAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var request = new IssueSignUpLinkRequest { RequestId = requestId.ToString() };
        var reply = await callOptions.InvokeAsync(() => client.IssueSignUpLinkAsync(request, callOptions.CreateHeaders(),
            callOptions.Deadline, cancellationToken).ResponseAsync);
        if (reply.Url.Length == 0) return null;

        if (!Uri.TryCreate(reply.Url, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && !(url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
            || url.AbsolutePath != "/complete-sign-up" || url.Query.Length != 0 || url.UserInfo.Length != 0
            || !url.Fragment.StartsWith("#token=", StringComparison.Ordinal) || url.Fragment.Length != 50 || reply.Email.Length == 0)
        {
            throw new InvalidOperationException("Identity returned an invalid registration delivery.");
        }

        return new IssuedRegistrationLink(url, reply.Email, reply.Language);
    }
}
