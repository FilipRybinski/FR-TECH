namespace Shared.Core.Configuration;

public sealed class RoutesConfiguration
{
    public NotificationRoutes NotificationRoutes { get; set; } = new();
    public IdentityRoutes IdentityRoutes { get; set; } = new();
    public ActionTokensRoutes ActionTokensRoutes { get; set; } = new();
}

/// <summary>ActionTokens is internal only: call it directly, never through the public Gateway.</summary>
public sealed class ActionTokensRoutes
{
    public string Issue { get; set; } = string.Empty;
    public string Consume { get; set; } = string.Empty;

    /// <summary>Reads a token without using it (the caller consumes it inside its own transaction).</summary>
    public string Check { get; set; } = string.Empty;

    public string Revoke { get; set; } = string.Empty;
}

public sealed class NotificationRoutes
{
    
}

public sealed class IdentityRoutes
{
    /// <summary>Internal user lookup; <c>{0}</c> is replaced with the user id.</summary>
    public string GetUser { get; set; } = string.Empty;

    /// <summary>Internal: creates a link that turns off e-mail notifications; <c>{0}</c> is replaced with the user id.</summary>
    public string CreateUnsubscribeLink { get; set; } = string.Empty;

    /// <summary>Internal batch lookup of users (POST, body <c>{ ids }</c>), e.g. for the recipients of an admin message.</summary>
    public string GetUsers { get; set; } = string.Empty;

    /// <summary>Internal: access changes since <c>?since=</c>, read by every service at start-up (decision D2).</summary>
    public string GetAccessChanges { get; set; } = string.Empty;
}
