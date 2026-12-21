using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Infrastructure.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

public sealed class StorageProvidersTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_google_can_be_resolved(bool googleEnabled)
    {
        var configuration = new PhotoDropConfiguration
        {
            Providers = new ProvidersConfiguration
            {
                Google = new ProviderConfiguration { Enabled = googleEnabled, ClientId = "google-client" },
            },
        };

        using var services = new ServiceCollection().AddHttpClient().BuildServiceProvider();
        var providers = new StorageProviders(Options.Create(configuration), services.GetRequiredService<IHttpClientFactory>(),
            new HostingEnvironment { EnvironmentName = Environments.Production }, services);

        Assert.IsType<GoogleDriveProvider>(providers.FindAny(StorageProviderKey.Google));
        Assert.Equal(googleEnabled, providers.Find(StorageProviderKey.Google) is not null);
        Assert.Equal(googleEnabled ? 1 : 0, providers.Enabled.Count);
        Assert.Null(providers.Find(StorageProviderKey.Unavailable));
        Assert.Null(providers.FindAny(StorageProviderKey.Unavailable));
    }
}
