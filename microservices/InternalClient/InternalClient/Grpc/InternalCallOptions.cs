using Grpc.Core;
using InternalClient.Exceptions;
using InternalClient.Tokens;

namespace InternalClient.Grpc;

public sealed class InternalCallOptions(IInternalTokenFactory tokenFactory, TimeProvider timeProvider)
{
    public DateTime Deadline => timeProvider.GetUtcNow().UtcDateTime.AddSeconds(10);

    public Metadata CreateHeaders() => new() { { "authorization", $"Bearer {tokenFactory.CreateToken()}" } };

    public async Task<T> InvokeAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (RpcException exception) when (exception.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new InternalClientException();
        }
    }
}
