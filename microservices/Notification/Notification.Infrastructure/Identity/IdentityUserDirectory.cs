using Grpc.Core;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;
using Notification.Application.Abstractions;

namespace Notification.Infrastructure.Identity;

/// <summary>Reads users from Identity over internal gRPC.</summary>
internal sealed class IdentityUserDirectory(IdentityRpc.IdentityRpcClient client, InternalCallOptions callOptions) : IUserDirectory
{
    public async Task<DirectoryUser?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await callOptions.InvokeAsync(() => client.GetUserAsync(new UserRequest { Id = id.ToString() },
                callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
            return MapUser(response);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<DirectoryUser>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var request = new UsersRequest();
        request.Ids.AddRange(ids.Select(id => id.ToString()));
        var response = await callOptions.InvokeAsync(() => client.GetUsersAsync(request,
            callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
        return response.Users.Select(MapUser).ToList();
    }

    public async Task<string?> CreateUnsubscribeUrlAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await callOptions.InvokeAsync(() => client.CreateUnsubscribeLinkAsync(
                new UserRequest { Id = id.ToString() }, callOptions.CreateHeaders(), callOptions.Deadline,
                cancellationToken).ResponseAsync);
            return response.Url;
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    private static DirectoryUser MapUser(UserReply user) =>
        new(Guid.Parse(user.Id), user.Email, user.Name, user.Surname, user.EmailNotifications,
            user.Language.Length == 0 ? "pl" : user.Language);
}
