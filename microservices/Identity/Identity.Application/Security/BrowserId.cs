using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Identity.Application.Security;

/// <summary>
/// The random value of the <c>browser_id</c> cookie (docs/ARCHITECTURE.md § 3.2 D-U10): 256 random bits, base64url like
/// a refresh token. It carries no information; the database stores only its SHA-256.
/// </summary>
public static class BrowserId
{
    /// <summary>Length of 32 bytes in base64url without padding.</summary>
    public const int Length = 43;

    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// The value when it has the exact shape of <see cref="Create"/>; otherwise null (a missing, empty, too long or
    /// malformed cookie is no identifier, so the browser counts as new and gets a fresh one).
    /// </summary>
    public static string? Validate(string? value) =>
        value is { Length: Length } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            && "AEIMQUYcgkosw048".Contains(value[^1]) // Four payload bits and two zero padding bits.
            ? value
            : null;

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
