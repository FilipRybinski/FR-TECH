namespace PhotoDrop.Application.Services;

/// <summary>Names of the cache entries, in one place so their lifetimes are easy to review.</summary>
internal static class CacheKeys
{
    public static string OAuthState(string state) => $"oauth:{state}";
    public static string AccessToken(string credentialsKey) => $"at:{credentialsKey}";
    public static string Test(Guid testId) => $"test:{testId}";
    public static string UploadState(Guid uploadId) => $"upload:{uploadId}";
    public static string Summary(Guid ownerUserId) => $"summary:{ownerUserId}";
    public static string Rate(string bucket) => $"rate:{bucket}";
}
