using System.Globalization;
using System.Net;
using InternalClient.Requests;
using Shared.Application.Routes;
using Shared.Core.Access;

namespace Shared.Infrastructure.Access;

/// <summary>Access changes made while this instance was not running, read once at start-up.</summary>
public interface IAccessChangesSource
{
    Task<IReadOnlyList<UserAccessChanged>> GetSinceAsync(DateTime since, CancellationToken cancellationToken);
}

/// <summary>Reads them from Identity (<c>GET /Identity/internal/access-changes?since=</c>, internal token).</summary>
internal sealed class IdentityAccessChangesSource(IInternalRequestSender requestSender, IRoutes routes) : IAccessChangesSource
{
    public async Task<IReadOnlyList<UserAccessChanged>> GetSinceAsync(DateTime since, CancellationToken cancellationToken)
    {
        var baseUrl = routes.RoutesConfiguration.IdentityRoutes.GetAccessChanges;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("RoutesConfiguration.IdentityRoutes.GetAccessChanges is not set");
        }

        var url = $"{baseUrl}?since={Uri.EscapeDataString(since.ToString("O", CultureInfo.InvariantCulture))}";
        var response = await requestSender.SendRequestAsync<object, List<UserAccessChanged>>(url, HttpMethod.Get, cancellationToken);
        if (response.HttpResponse.StatusCode != HttpStatusCode.OK)
        {
            response.HttpResponse.EnsureSuccessStatusCode();
        }

        return response.DeserializedResponseBody ?? [];
    }
}
