namespace Identity.Core.Configuration;

public sealed class GoogleLoginConfiguration
{
    public const string CallbackPath = "/Identity/Google/Callback";

    public bool Enabled { get; set; }
    public string PublicOrigin { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}
