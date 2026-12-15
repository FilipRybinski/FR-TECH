using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Infrastructure.Storage;

/// <summary>Registers Google Drive and its development simulator.</summary>
internal sealed class StorageProviders : IStorageProviders
{
    public const string HttpClientName = "photodrop-storage";
    private readonly IStorageProvider? _google;

    public StorageProviders(IOptions<PhotoDropConfiguration> options, IHttpClientFactory httpClientFactory, IHostEnvironment environment,
        IServiceProvider services)
    {
        var configuration = options.Value;
        var settings = configuration.Providers.Google;
        if (settings.UseFake)
        {
            if (!environment.IsDevelopment() || services.GetService(typeof(FakeStorageStore)) is not FakeStorageStore store)
            {
                throw new InvalidOperationException("PhotoDropConfiguration.Providers.Google.UseFake is allowed only in Development.");
            }

            _google = new FakeStorageProvider(store, configuration);
        }
        else if (!string.IsNullOrWhiteSpace(settings.ClientId))
        {
            _google = new GoogleDriveProvider(httpClientFactory.CreateClient(HttpClientName), settings, configuration.Limits,
                services.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System);
        }

        Enabled = settings.Enabled && _google is not null ? [_google] : [];
    }

    public IReadOnlyList<IStorageProvider> Enabled { get; }

    public IStorageProvider? Find(StorageProviderKey key) => Enabled.Count == 0 ? null : FindAny(key);

    /// <summary>Resolves Google Drive for existing collections even when new Google connections are disabled.</summary>
    public IStorageProvider? FindAny(StorageProviderKey key) => key == StorageProviderKey.Google ? _google : null;
}
