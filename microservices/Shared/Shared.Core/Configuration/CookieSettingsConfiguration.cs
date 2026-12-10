namespace Shared.Core.Configuration;

/// <summary>Path and domain of the session cookies; how long they live is decided by Identity's refresh tokens.</summary>
public sealed class CookieSettingsConfiguration
{
    public string Path { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
}