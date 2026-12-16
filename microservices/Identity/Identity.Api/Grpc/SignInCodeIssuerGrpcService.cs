using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Queries.SignUp;
using InternalClient.Grpc.Identity;
using Microsoft.AspNetCore.Authorization;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Grpc;

[Authorize(Policy = AuthPolicies.SignInCodeIssuer)]
internal sealed class SignInCodeIssuerGrpcService(
    IQueryHandler<IssueSignInCode, IssuedSignInCode?> issueSignInCode,
    IQueryHandler<IssueSignUpLink, SignUpLinkDelivery?> issueSignUpLink,
    IQueryHandler<IssueTwoFactorDisableLink, TwoFactorDisableLinkDelivery?> issueTwoFactorDisableLink)
    : SignInCodeIssuerRpc.SignInCodeIssuerRpcBase
{
    public override async Task<IssueSignInCodeReply> IssueSignInCode(IssueSignInCodeRequest request, ServerCallContext context)
    {
        // An empty account id is an address without an account (a registration code); anything else must be a valid id.
        var userId = Guid.Empty;
        if ((request.UserId.Length != 0 && (!Guid.TryParseExact(request.UserId, "D", out userId) || userId == Guid.Empty))
            || !Guid.TryParseExact(request.RequestId, "D", out var requestId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid account or request ID."));
        }

        var issued = await issueSignInCode.HandleAsync(new IssueSignInCode(userId, requestId), context.CancellationToken);
        return issued is null ? new IssueSignInCodeReply() : new IssueSignInCodeReply
        {
            Code = issued.Code,
            Email = issued.Email,
            Language = issued.Language,
            ExpiresAt = Timestamp.FromDateTime(issued.ExpiresAt),
        };
    }

    public override async Task<IssueSignUpLinkReply> IssueSignUpLink(IssueSignUpLinkRequest request, ServerCallContext context)
    {
        if (!Guid.TryParseExact(request.RequestId, "D", out var requestId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid request ID."));
        }

        var issued = await issueSignUpLink.HandleAsync(new IssueSignUpLink(requestId), context.CancellationToken);
        return issued is null ? new IssueSignUpLinkReply() : new IssueSignUpLinkReply
        {
            Url = issued.Url,
            Email = issued.Email,
            Language = issued.Language,
        };
    }

    public override async Task<IssueTwoFactorDisableLinkReply> IssueTwoFactorDisableLink(IssueTwoFactorDisableLinkRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParseExact(request.RequestId, "D", out var linkId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid request ID."));
        }

        var issued = await issueTwoFactorDisableLink.HandleAsync(new IssueTwoFactorDisableLink(linkId), context.CancellationToken);
        return issued is null ? new IssueTwoFactorDisableLinkReply() : new IssueTwoFactorDisableLinkReply
        {
            Url = issued.Url,
            Email = issued.Email,
            Language = issued.Language,
            ExpiresAt = Timestamp.FromDateTime(DateTime.SpecifyKind(issued.ExpiresAt, DateTimeKind.Utc)),
        };
    }
}
