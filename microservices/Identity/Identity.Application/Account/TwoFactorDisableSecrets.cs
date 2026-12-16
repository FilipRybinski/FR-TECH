using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Identity.Application.Account;

/// <summary>Secrets of the D1 links: 32 random bytes (43 characters), only the purpose-prefixed SHA-256 is stored.</summary>
public static class TwoFactorDisableSecrets
{
    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static bool IsToken(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes("two-factor-disable:" + token));
}
