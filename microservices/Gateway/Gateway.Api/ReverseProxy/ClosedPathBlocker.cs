namespace Gateway.Api.ReverseProxy;

/// <summary>
/// Paths the Gateway never forwards (answer 404, Identity is not called). Two sets:
/// the endpoints that no longer exist (<c>ConfirmEmail</c>, <c>ResendConfirmationEmail</c>) are closed in code, so no setting
/// can open them again, and a rollback to an older Identity image cannot bring them back; the list
/// <c>Gateway:ClosedPaths</c> holds paths that are closed for a while (for example while an older Identity image runs).
/// An entry matches the path and everything below it, segment by segment, ignoring case. A segment <c>*</c> or <c>{name}</c>
/// matches any one segment. <c>/Identity/ConfirmEmail</c> does not close <c>/Identity/ConfirmEmailChange</c>.
/// </summary>
internal static class ClosedPathBlocker
{
    internal const string ConfigurationKey = "Gateway:ClosedPaths";

    internal static readonly IReadOnlyList<string> Permanent = ["/Identity/ConfirmEmail", "/Identity/ResendConfirmationEmail"];

    public static bool IsClosed(PathString path, IEnumerable<string>? configured)
    {
        var requested = Segments(path.Value);
        if (requested.Count == 0)
        {
            return false;
        }

        foreach (var entry in Permanent.Concat(configured ?? []))
        {
            var closed = Segments(entry);
            if (closed.Count > 0 && closed.Count <= requested.Count && Enumerable.Range(0, closed.Count).All(i => Matches(closed[i], requested[i])))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(string closed, string requested) =>
        closed == "*" || (closed.Length > 2 && closed[0] == '{' && closed[^1] == '}')
        || string.Equals(closed, requested, StringComparison.OrdinalIgnoreCase);

    private static List<string> Segments(string? value) =>
        string.IsNullOrEmpty(value)
            ? []
            : Uri.UnescapeDataString(value).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment.Trim()).Where(segment => segment.Length > 0).ToList();

    public static WebApplication UseClosedPathBlocker(this WebApplication app)
    {
        UseClosedPathBlocker((IApplicationBuilder)app, app.Configuration.GetSection(ConfigurationKey).Get<string[]>() ?? []);
        return app;
    }

    internal static IApplicationBuilder UseClosedPathBlocker(this IApplicationBuilder app, IReadOnlyList<string> configured)
    {
        app.Use(async (context, next) =>
        {
            if (IsClosed(context.Request.Path, configured))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });
        return app;
    }
}
