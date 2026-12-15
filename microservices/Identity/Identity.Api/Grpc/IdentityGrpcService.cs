using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Identity.Application.Admin;
using Identity.Application.Queries.CreateUnsubscribeLink;
using Identity.Application.Queries.GetInternalUser;
using Identity.Application.Queries.SignIn;
using Identity.Core.DTO;
using InternalClient.Grpc.Identity;
using Microsoft.AspNetCore.Authorization;
using Shared.Core.Abstractions;
using Shared.Core.Access;
using Shared.Core.Policies;

namespace Identity.Api.Grpc;

[Authorize(Policy = AuthPolicies.Internal)]
internal sealed class IdentityGrpcService(
    IQueryHandler<GetInternalUser, InternalUserDto?> getUser,
    IQueryHandler<GetInternalUsers, InternalUsersDto> getUsers,
    IQueryHandler<CreateUnsubscribeLink, UnsubscribeLinkDto?> createUnsubscribeLink,
    IQueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>> getAccessChanges,
    IQueryHandler<IssueSignInCode, IssuedSignInCode?> issueSignInCode)
    : IdentityRpc.IdentityRpcBase
{
    public override async Task<UserReply> GetUser(UserRequest request, ServerCallContext context)
    {
        var user = await getUser.HandleAsync(new GetInternalUser(ParseId(request.Id)), context.CancellationToken);
        return user is null ? throw UserNotFound() : MapUser(user);
    }

    public override async Task<UsersReply> GetUsers(UsersRequest request, ServerCallContext context)
    {
        if (request.Ids.Count is 0 or > GetInternalUsersHandler.MaxIds)
        {
            throw InvalidArgument($"Provide between 1 and {GetInternalUsersHandler.MaxIds} user IDs.");
        }

        var users = await getUsers.HandleAsync(new GetInternalUsers(request.Ids.Select(ParseId).ToArray()),
            context.CancellationToken);
        return new UsersReply { Users = { users.Users.Select(MapUser) } };
    }

    public override async Task<UnsubscribeReply> CreateUnsubscribeLink(UserRequest request, ServerCallContext context)
    {
        var link = await createUnsubscribeLink.HandleAsync(new CreateUnsubscribeLink(ParseId(request.Id)),
            context.CancellationToken);
        return link is null ? throw UserNotFound() : new UnsubscribeReply { Url = link.Url };
    }

    public override async Task<AccessChangesReply> GetAccessChanges(AccessChangesRequest request, ServerCallContext context)
    {
        var changes = await getAccessChanges.HandleAsync(new GetAccessChanges(ParseSince(request.Since)),
            context.CancellationToken);
        return new AccessChangesReply
        {
            Changes =
            {
                changes.Select(change => new AccessChange
                {
                    UserId = change.UserId.ToString(),
                    AccessStamp = change.AccessStamp.ToString(),
                    // Postgres stores UTC in this timestamp column without a time zone.
                    ChangedAt = Timestamp.FromDateTime(DateTime.SpecifyKind(change.ChangedAt, DateTimeKind.Utc)),
                }),
            },
        };
    }

    public override async Task<IssueSignInCodeReply> IssueSignInCode(IssueSignInCodeRequest request, ServerCallContext context)
    {
        var issued = await issueSignInCode.HandleAsync(
            new IssueSignInCode(ParseId(request.UserId), ParseId(request.RequestId), request.Email, ParseSince(request.ExpiresAt)),
            context.CancellationToken);
        // Empty = nothing to send. The code is not logged anywhere on the way.
        return issued is null ? new IssueSignInCodeReply() : new IssueSignInCodeReply { Code = issued.Code, Language = issued.Language };
    }

    private static UserReply MapUser(InternalUserDto user) => new()
    {
        Id = user.Id.ToString(),
        Email = user.Email,
        EmailNotifications = user.EmailNotifications,
        Language = user.Language,
        EmailConfirmed = user.EmailConfirmed,
    };

    private static Guid ParseId(string id) =>
        Guid.TryParseExact(id, "D", out var value) ? value : throw InvalidArgument("Invalid user ID.");

    private static DateTime ParseSince(Timestamp? since)
    {
        if (since is null) throw InvalidArgument("Provide a valid since timestamp.");

        try
        {
            return since.ToDateTime();
        }
        catch (InvalidOperationException)
        {
            throw InvalidArgument("Provide a valid since timestamp.");
        }
    }

    private static RpcException UserNotFound() => new(new Status(StatusCode.NotFound, "User not found."));

    private static RpcException InvalidArgument(string message) => new(new Status(StatusCode.InvalidArgument, message));
}
