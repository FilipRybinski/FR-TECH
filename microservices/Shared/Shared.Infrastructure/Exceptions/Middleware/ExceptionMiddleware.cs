using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Shared.Core.Exceptions;
using Shared.Core.Resources;
using Shared.Infrastructure.Localization;
using Shared.Infrastructure.Validation;

namespace Shared.Infrastructure.Exceptions.Middleware;

internal sealed class ExceptionMiddleware(MessageCatalog messages, ILogger<ExceptionMiddleware> logger) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away: nobody reads the response, and it is not a server error worth logging.
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            }
        }
        catch (Exception e) when (!context.Response.HasStarted)
        {
            await HandleExceptionAsync(e, context);
        }
    }

    private async Task HandleExceptionAsync(Exception exception, HttpContext context)
    {
        int statusCode;
        ErrorResponse error;
        if (exception is CustomException custom)
        {
            statusCode = custom.StatusCode;
            // Translated into the request language; the English message is the fallback.
            error = new ErrorResponse(custom.Code, messages.Find(custom.MessageKey, custom.MessageArgs) ?? custom.Message)
            {
                Details = custom.Details?.ToDictionary(),
            };
            if (custom.RetryAfter is { } retryAfter)
            {
                context.Response.Headers[HeaderNames.RetryAfter] = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
            }
        }
        else
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
            statusCode = StatusCodes.Status500InternalServerError;
            error = new ErrorResponse("Error", SharedMessages.Error);
        }

        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(error);
    }
}
