namespace Gateway.Api.ReverseProxy;

/// <summary>
/// Service-to-service endpoints (<c>/{Service}/internal/...</c>, policy <c>Internal</c>) are called by their internal URL,
/// never through the Gateway. Answering 404 here keeps them off the public surface even if a token check fails open.
/// </summary>
internal static class InternalPathBlocker
{
    public static bool IsInternalPath(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        // Decoded path, case-insensitive, so "/Identity/Internal/..." or "/identity/%69nternal" are blocked too.
        foreach (var segment in value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(Uri.UnescapeDataString(segment).Trim(), "internal", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static WebApplication UseInternalPathBlocker(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (IsInternalPath(context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });
        return app;
    }
}
