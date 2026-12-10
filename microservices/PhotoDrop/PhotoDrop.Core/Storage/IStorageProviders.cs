using PhotoDrop.Core.Enums;

namespace PhotoDrop.Core.Storage;

/// <summary>The clouds turned on in configuration (§ 4.3, decision D5).</summary>
public interface IStorageProviders
{
    /// <summary>Enabled providers in display order.</summary>
    IReadOnlyList<IStorageProvider> Enabled { get; }

    /// <summary>The provider, or null when it is turned off.</summary>
    IStorageProvider? Find(StorageProviderKey key);

    /// <summary>The provider even when turned off (closing an event of a cloud turned off later must still revoke).</summary>
    IStorageProvider? FindAny(StorageProviderKey key);
}
