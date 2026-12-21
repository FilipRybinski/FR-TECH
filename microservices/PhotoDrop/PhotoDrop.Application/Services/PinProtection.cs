using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PhotoDrop.Core.Configuration;

namespace PhotoDrop.Application.Services;

/// <summary>
/// PIN of an event (§ 6.2): PBKDF2-SHA256 with 100 000 iterations and a random salt; after a correct PIN the guest gets a
/// <c>pinToken</c> signed with HMAC-SHA256 and bound to the event and the device, valid for 12 hours.
/// </summary>
public sealed class PinProtection(IOptions<PhotoDropConfiguration> options, TimeProvider timeProvider)
{
    private const int Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string pin, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// Short fingerprint of the stored PIN hash. Every new PIN gets a new salt, so a token issued for an older PIN
    /// stops working at once when the owner changes or switches off the PIN (§ 6.2).
    /// </summary>
    private static string Stamp(string pinHash) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(pinHash))[..8])
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public (string Token, DateTime ExpiresAt) IssueToken(Guid eventId, Guid deviceId, string pinHash)
    {
        var expires = timeProvider.GetUtcNow().UtcDateTime + options.Value.Limits.PinTokenLifetime;
        var payload = $"{eventId:N}.{deviceId:N}.{new DateTimeOffset(expires, TimeSpan.Zero).ToUnixTimeSeconds()}.{Stamp(pinHash)}";
        return ($"{payload}.{Sign(payload)}", expires);
    }

    public bool IsValid(string? token, Guid eventId, Guid deviceId, string pinHash)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 5 || parts[0] != eventId.ToString("N") || parts[1] != deviceId.ToString("N")
            || !long.TryParse(parts[2], out var expires) || parts[3] != Stamp(pinHash))
        {
            return false;
        }

        var payload = string.Join('.', parts[..4]);
        var expected = Encoding.ASCII.GetBytes(Sign(payload));
        var given = Encoding.ASCII.GetBytes(parts[4]);
        return CryptographicOperations.FixedTimeEquals(expected, given)
               && DateTimeOffset.FromUnixTimeSeconds(expires) > timeProvider.GetUtcNow();
    }

    private string Sign(string payload)
    {
        using var hmac = new HMACSHA256(Key());
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private byte[] Key()
    {
        var configured = options.Value.PinTokenKey;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Convert.FromBase64String(configured);
        }

        // Without its own key, derive one from the token encryption key so a restart keeps tokens valid.
        var encryption = options.Value.TokenEncryption;
        var source = encryption.Keys.GetValueOrDefault(encryption.CurrentKeyId)
                     ?? throw new InvalidOperationException("PhotoDropConfiguration.PinTokenKey or a token encryption key is required.");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromBase64String(source), 32, info: "fr-tech-pin-token"u8.ToArray());
    }
}
