using System.Net;

namespace InternalClient.DTO;

public sealed class InternalClientResponse<T> where T : class
{
    public required HttpResponseMessage HttpResponse { get; init; }
    public T? DeserializedResponseBody { get; set; }
}