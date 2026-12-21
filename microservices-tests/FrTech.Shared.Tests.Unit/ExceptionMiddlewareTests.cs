using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shared.Infrastructure.Exceptions.Middleware;
using Shared.Infrastructure.Localization;

namespace FrTech.Shared.Tests.Unit;

public class ExceptionMiddlewareTests
{
    private readonly ExceptionMiddleware _middleware = new(
        new MessageCatalog(Options.Create(new MessageCatalogOptions())), NullLogger<ExceptionMiddleware>.Instance);

    [Fact]
    public async Task A_request_the_client_aborted_ends_with_499_and_no_error_body()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token, Response = { Body = new MemoryStream() } };

        await _middleware.InvokeAsync(context, ctx => Task.FromCanceled(ctx.RequestAborted));

        Assert.Equal(StatusCodes.Status499ClientClosedRequest, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task A_cancellation_the_client_did_not_cause_is_still_a_server_error()
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };

        await _middleware.InvokeAsync(context, _ => throw new TaskCanceledException("upstream timeout"));

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }
}
