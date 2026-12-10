namespace PhotoDrop.Core.Storage;

/// <summary>Steps of the connection test (§ 4.7), in order.</summary>
public static class TestSteps
{
    public const string Auth = "auth";
    public const string Folder = "folder";
    public const string ServerWrite = "serverWrite";
    public const string BrowserUpload = "browserUpload";
    public const string Verify = "verify";
    public const string Cleanup = "cleanup";
    public const string Quota = "quota";

    public static readonly IReadOnlyList<string> All = [Auth, Folder, ServerWrite, BrowserUpload, Verify, Cleanup, Quota];
}

/// <summary>Status of one step: <c>ok</c>, <c>warn</c>, <c>fail</c> or <c>skipped</c>.</summary>
public static class TestStepStatus
{
    public const string Ok = "ok";
    public const string Warn = "warn";
    public const string Fail = "fail";
    public const string Skipped = "skipped";
}

/// <summary>
/// One step of a test as stored (jsonb) and returned. <see cref="Code"/> names the problem (<c>TOKEN_INVALID</c>,
/// <c>LOW_SPACE</c>, …) and selects the translated message; <see cref="Value"/> is its number (free bytes, photos).
/// </summary>
public sealed record ConnectionTestStep(string Key, string Status, string? Code, long? Value, long DurationMs);

/// <summary>Result of a test; <see cref="Ok"/> = no step failed.</summary>
public sealed record ConnectionTestResult(bool Ok, DateTime TestedAt, IReadOnlyList<ConnectionTestStep> Steps);
