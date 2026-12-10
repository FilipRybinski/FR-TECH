using Google.Protobuf.WellKnownTypes;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;
using Shared.Core.Access;

namespace Shared.Infrastructure.Access;

/// <summary>Access changes made while this instance was not running, read once at start-up.</summary>
public interface IAccessChangesSource
{
    Task<IReadOnlyList<UserAccessChanged>> GetSinceAsync(DateTime since, CancellationToken cancellationToken);
}

/// <summary>Reads them from the authenticated Identity gRPC endpoint.</summary>
internal sealed class IdentityAccessChangesSource(IdentityRpc.IdentityRpcClient client, InternalCallOptions callOptions)
    : IAccessChangesSource
{
    public async Task<IReadOnlyList<UserAccessChanged>> GetSinceAsync(DateTime since, CancellationToken cancellationToken)
    {
        var request = new AccessChangesRequest { Since = since.ToUniversalTime().ToTimestamp() };
        var response = await callOptions.InvokeAsync(() => client.GetAccessChangesAsync(request,
            headers: callOptions.CreateHeaders(), deadline: callOptions.Deadline, cancellationToken: cancellationToken).ResponseAsync);
        return response.Changes.Select(change => new UserAccessChanged(
            Guid.Parse(change.UserId), Guid.Parse(change.AccessStamp), change.ChangedAt.ToDateTime())).ToArray();
    }
}
