using ActionTokens.Contracts;
using Grpc.Core;
using Identity.Application.Services;
using InternalClient.Grpc;
using InternalClient.Grpc.ActionTokens;

namespace Identity.Infrastructure.Clients;

internal sealed class ActionTokensClient(ActionTokenRpc.ActionTokenRpcClient client, InternalCallOptions callOptions)
    : IActionTokensClient
{
    public Task<IssuedActionToken?> IssueAsync(ActionTokenPurpose purpose, Guid userId, Guid requestId, Guid? subjectStamp,
        CancellationToken cancellationToken) =>
        IssueAsync(new IssueActionToken(purpose, userId, RequestId: requestId, SubjectStamp: subjectStamp), cancellationToken);

    public Task<IssuedActionToken?> IssueReusableAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken) =>
        IssueAsync(new IssueActionToken(purpose, userId, MaxUses: null, RevokePrevious: false), cancellationToken);

    private async Task<IssuedActionToken?> IssueAsync(IssueActionToken request, CancellationToken cancellationToken)
    {
        var message = new IssueRequest
        {
            Purpose = (int)request.Purpose,
            SubjectId = request.SubjectId.ToString(),
            RevokePrevious = request.RevokePrevious,
        };
        if (request.Lifetime is { } lifetime) message.LifetimeTicks = lifetime.Ticks;
        if (request.MaxUses is { } maxUses) message.MaxUses = maxUses;
        if (request.RequestId is { } requestId) message.RequestId = requestId.ToString();
        if (request.SubjectStamp is { } stamp) message.SubjectStamp = stamp.ToString();

        try
        {
            var response = await callOptions.InvokeAsync(() => client.IssueAsync(
                message, callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
            return new IssuedActionToken(response.Token, response.ExpiresAt.ToDateTime(),
                TimeSpan.FromTicks(response.LifetimeTicks));
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.ResourceExhausted)
        {
            return null;
        }
    }

    public async Task<Guid?> CheckAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        (await CheckStampedAsync(purpose, token, cancellationToken))?.SubjectId;

    public async Task<Guid?> ConsumeAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        (await ConsumeStampedAsync(purpose, token, cancellationToken))?.SubjectId;

    public Task<StampedActionToken?> CheckStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        VerifyAsync(() => client.CheckAsync(new VerifyRequest { Purpose = (int)purpose, Token = token },
            callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);

    public Task<StampedActionToken?> ConsumeStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        VerifyAsync(() => client.ConsumeAsync(new VerifyRequest { Purpose = (int)purpose, Token = token },
            callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);

    public async Task RevokeAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken)
    {
        await callOptions.InvokeAsync(() => client.RevokeAsync(
            new RevokeRequest { Purpose = (int)purpose, SubjectId = userId.ToString() },
            callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
    }

    private async Task<StampedActionToken?> VerifyAsync(Func<Task<VerifyReply>> call)
    {
        try
        {
            var response = await callOptions.InvokeAsync(call);
            return new StampedActionToken(Guid.Parse(response.SubjectId),
                response.HasSubjectStamp ? Guid.Parse(response.SubjectStamp) : null);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.InvalidArgument)
        {
            // Invalid, expired, revoked or used-up token.
            return null;
        }
    }
}
