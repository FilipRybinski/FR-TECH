using ActionTokens.Contracts;
using ActionTokens.Core.Exceptions;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using InternalClient.Grpc.ActionTokens;
using Microsoft.AspNetCore.Authorization;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace ActionTokens.Api.Grpc;

[Authorize(Policy = AuthPolicies.Internal)]
public sealed class ActionTokenGrpcService(
    IQueryHandler<IssueActionToken, IssuedActionToken?> issueHandler,
    IQueryHandler<CheckActionToken, CheckedActionToken> checkHandler,
    IQueryHandler<ConsumeActionToken, ConsumedActionToken> consumeHandler,
    ICommandHandler<RevokeActionTokens> revokeHandler) : ActionTokenRpc.ActionTokenRpcBase
{
    public override async Task<IssueReply> Issue(IssueRequest request, ServerCallContext context)
    {
        var command = new IssueActionToken(
            (ActionTokenPurpose)request.Purpose,
            ParseId(request.SubjectId, "subject_id"),
            request.HasLifetimeTicks ? TimeSpan.FromTicks(request.LifetimeTicks) : null,
            request.HasMaxUses ? request.MaxUses : null,
            request.RevokePrevious,
            request.HasRequestId ? ParseId(request.RequestId, "request_id") : null,
            request.HasSubjectStamp ? ParseId(request.SubjectStamp, "subject_stamp") : null);

        IssuedActionToken? issued;
        try
        {
            issued = await issueHandler.HandleAsync(command, context.CancellationToken);
        }
        catch (InvalidActionTokenRequestException exception)
        {
            throw InvalidArgument(exception.Message);
        }

        if (issued is null)
        {
            throw new RpcException(new Status(StatusCode.ResourceExhausted, "Token issuance is on cooldown."));
        }

        return new IssueReply
        {
            Token = issued.Token,
            ExpiresAt = ToTimestamp(issued.ExpiresAt),
            LifetimeTicks = issued.Lifetime.Ticks
        };
    }

    public override async Task<VerifyReply> Check(VerifyRequest request, ServerCallContext context)
    {
        var query = new CheckActionToken((ActionTokenPurpose)request.Purpose, request.Token);
        try
        {
            var token = await checkHandler.HandleAsync(query, context.CancellationToken);
            return Reply(token.SubjectId, token.ExpiresAt, token.SubjectStamp);
        }
        catch (InvalidActionTokenException exception)
        {
            throw InvalidArgument(exception.Message);
        }
    }

    public override async Task<VerifyReply> Consume(VerifyRequest request, ServerCallContext context)
    {
        var command = new ConsumeActionToken((ActionTokenPurpose)request.Purpose, request.Token);
        try
        {
            var token = await consumeHandler.HandleAsync(command, context.CancellationToken);
            return Reply(token.SubjectId, null, token.SubjectStamp);
        }
        catch (InvalidActionTokenException exception)
        {
            throw InvalidArgument(exception.Message);
        }
    }

    public override async Task<Empty> Revoke(RevokeRequest request, ServerCallContext context)
    {
        var command = new RevokeActionTokens((ActionTokenPurpose)request.Purpose, ParseId(request.SubjectId, "subject_id"));
        await revokeHandler.HandleAsync(command, context.CancellationToken);
        return new Empty();
    }

    private static VerifyReply Reply(Guid subjectId, DateTime? expiresAt, Guid? subjectStamp)
    {
        var reply = new VerifyReply { SubjectId = subjectId.ToString() };
        if (expiresAt is { } expires) reply.ExpiresAt = ToTimestamp(expires);
        if (subjectStamp is { } stamp) reply.SubjectStamp = stamp.ToString();
        return reply;
    }

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) ? id : throw InvalidArgument($"Invalid {field}.");

    private static RpcException InvalidArgument(string detail) => new(new Status(StatusCode.InvalidArgument, detail));

    // The database stores UTC in a column without a time zone.
    private static Timestamp ToTimestamp(DateTime value) => Timestamp.FromDateTime(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
