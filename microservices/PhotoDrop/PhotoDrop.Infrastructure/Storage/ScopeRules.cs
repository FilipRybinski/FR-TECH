namespace PhotoDrop.Infrastructure.Storage;

/// <summary>Limits access to files created by the application.</summary>
internal static class ScopeRules
{
    private const string GoogleDriveFile = "https://www.googleapis.com/auth/drive.file";

    public static readonly IReadOnlyList<string> GoogleRequested = ["openid", "email", GoogleDriveFile];

    private static readonly IReadOnlyList<string> GoogleAllowed =
        ["openid", "email", "https://www.googleapis.com/auth/userinfo.email", GoogleDriveFile];

    public static bool AreMinimal(IReadOnlyCollection<string> granted) =>
        ProviderHttp.ScopesWithin(granted, GoogleDriveFile, GoogleAllowed);
}
