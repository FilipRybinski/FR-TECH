namespace PhotoDrop.Core.Configuration;

/// <summary>Section <c>PhotoDropConfiguration</c> (secret <c>PHOTODROP_SETTINGS</c>).</summary>
public sealed class PhotoDropConfiguration
{
    /// <summary>Public address of the app, e.g. <c>https://fr-tech.pl</c>: guest links <c>{PublicBaseUrl}/e/{code}</c>
    /// and OAuth callbacks <c>{PublicBaseUrl}/PhotoDrop/connections/{provider}/callback</c>.</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>Origin of the frontend sent with Google's resumable session, so the browser may PUT to it (CORS).</summary>
    public string AppOrigin { get; set; } = string.Empty;

    public ProvidersConfiguration Providers { get; set; } = new();
    public TokenEncryptionConfiguration TokenEncryption { get; set; } = new();
    public LimitsConfiguration Limits { get; set; } = new();
    public JobsConfiguration Jobs { get; set; } = new();

    /// <summary>Redis for rate limits, OAuth state, access tokens and the summary cache; empty = memory (one instance only).</summary>
    public string RedisConnectionString { get; set; } = string.Empty;

    /// <summary>Key of the HMAC that signs PIN tokens (base64, 32 bytes); falls back to a key derived from the token keys.</summary>
    public string PinTokenKey { get; set; } = string.Empty;

    /// <summary>Directory of the development fake cloud; empty = system temp.</summary>
    public string FakeStorageDirectory { get; set; } = string.Empty;
}

public sealed class ProvidersConfiguration
{
    public ProviderConfiguration Google { get; set; } = new();
}

/// <summary>
/// One cloud. Turned on only after an end-to-end test with real keys (decision D5). <see cref="UseFake"/> puts the
/// development fake behind this cloud's key (refused outside Development).
/// </summary>
public sealed class ProviderConfiguration
{
    public bool Enabled { get; set; }
    public bool UseFake { get; set; }

    /// <summary>Google OAuth client ID.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Google OAuth client secret.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Free space shown in the wizard ("za darmo 15 GB").</summary>
    public string FreeQuotaHint { get; set; } = string.Empty;
}

/// <summary>AES-256-GCM keys for refresh tokens (§ 6.1); rotation: add a key, switch <see cref="CurrentKeyId"/>, keep old ones to decrypt.</summary>
public sealed class TokenEncryptionConfiguration
{
    public string CurrentKeyId { get; set; } = string.Empty;

    /// <summary>Key id → base64 of 32 random bytes.</summary>
    public Dictionary<string, string> Keys { get; set; } = new();
}

public sealed class LimitsConfiguration
{
    public int GuestEventReadsPerMinutePerIp { get; set; } = 60;
    public int UploadsPerMinutePerIp { get; set; } = 120;
    public int UploadsPerHourPerEvent { get; set; } = 10_000;
    public int UnknownCodesPerMinutePerIp { get; set; } = 20;
    public int PinAttempts { get; set; } = 5;

    /// <summary>
    /// Wrong PINs of one event from one IP (any device) within <see cref="PinLockout"/>: the device id is chosen by the
    /// client, so without this cap a new id every few tries would allow unlimited guessing. Guests of one venue often
    /// share an IP (Wi-Fi), hence a cap well above <see cref="PinAttempts"/>.
    /// </summary>
    public int PinAttemptsPerIp { get; set; } = 30;
    public TimeSpan PinLockout { get; set; } = TimeSpan.FromMinutes(15);
    public int TestsPerWindow { get; set; } = 6;
    public TimeSpan TestWindow { get; set; } = TimeSpan.FromMinutes(10);
    public TimeSpan PinTokenLifetime { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Chunk of the browser's direct upload (Google needs a multiple of 256 KiB).</summary>
    public int DirectChunkSize { get; set; } = 8 * 1024 * 1024;

    /// <summary>Chunk for uploads proxied through PhotoDrop.</summary>
    public int ProxyChunkSize { get; set; } = 10 * 1024 * 1024;
}

public sealed class JobsConfiguration
{
    public bool Enabled { get; set; } = true;
    public TimeSpan AutoCloseInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How often the job looks for end reminders that are due (sensible range: 30 s to 2 min; the reminder is late by at most one interval).</summary>
    public TimeSpan EndReminderInterval { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan TokenCleanupInterval { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan UploadCleanupInterval { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan NotificationInterval { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan PendingCleanupInterval { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan HealthCheckInterval { get; set; } = TimeSpan.FromHours(24);
}
