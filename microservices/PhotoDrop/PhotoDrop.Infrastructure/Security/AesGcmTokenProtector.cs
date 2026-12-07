using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Configuration;

namespace PhotoDrop.Infrastructure.Security;

/// <summary>
/// AES-256-GCM with a random 96-bit nonce: <c>nonce | ciphertext | tag</c>. The key id is stored next to the ciphertext,
/// so keys can rotate: new tokens use <c>CurrentKeyId</c>, old ones are read with the key they were written with.
/// </summary>
internal sealed class AesGcmTokenProtector : ITokenProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly string _currentKeyId;
    private readonly IReadOnlyDictionary<string, byte[]> _keys;

    public AesGcmTokenProtector(IOptions<PhotoDropConfiguration> options)
    {
        var settings = options.Value.TokenEncryption;
        _keys = settings.Keys.ToDictionary(k => k.Key, k => Decode(k.Key, k.Value));
        if (string.IsNullOrWhiteSpace(settings.CurrentKeyId) || !_keys.ContainsKey(settings.CurrentKeyId))
        {
            throw new InvalidOperationException(
                "PhotoDropConfiguration.TokenEncryption.CurrentKeyId must name one of TokenEncryption.Keys.");
        }

        _currentKeyId = settings.CurrentKeyId;
    }

    public (byte[] Ciphertext, string KeyId) Protect(string plaintext)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + plain.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_keys[_currentKeyId], TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize, plain.Length), output.AsSpan(NonceSize + plain.Length), AssociatedData(_currentKeyId));
        CryptographicOperations.ZeroMemory(plain);
        return (output, _currentKeyId);
    }

    public string Unprotect(byte[] ciphertext, string keyId)
    {
        if (!_keys.TryGetValue(keyId, out var key) || ciphertext.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Unknown key or malformed ciphertext.");
        }

        var length = ciphertext.Length - NonceSize - TagSize;
        var plain = new byte[length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(ciphertext.AsSpan(0, NonceSize), ciphertext.AsSpan(NonceSize, length), ciphertext.AsSpan(NonceSize + length),
            plain, AssociatedData(keyId));
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>The key id is authenticated too, so a ciphertext cannot be relabelled with another key.</summary>
    private static byte[] AssociatedData(string keyId) => Encoding.UTF8.GetBytes($"photodrop:{keyId}");

    private static byte[] Decode(string keyId, string value)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(value);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"TokenEncryption key '{keyId}' is not base64.", exception);
        }

        return key.Length == 32 ? key : throw new InvalidOperationException($"TokenEncryption key '{keyId}' must have 32 bytes.");
    }
}
