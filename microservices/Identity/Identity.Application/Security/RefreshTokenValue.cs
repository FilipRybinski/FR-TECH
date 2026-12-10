using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Identity.Application.Security;

/// <summary>Raw refresh tokens: 256 random bits for the cookie, SHA-256 (hex) for the database.</summary>
public static class RefreshTokenValue
{
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
