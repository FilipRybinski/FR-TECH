using System.Security.Cryptography;

namespace PhotoDrop.Core.Codes;

/// <summary>
/// Guest codes (§ 6.2): 10 characters of Crockford base32 (no I, L, O, U), about 2^50 values, from a cryptographic
/// random source, so codes cannot be guessed or enumerated.
/// </summary>
public static class CodeGenerator
{
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int Length = 10;

    public static string NewCode() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>Whether a value can be a code at all (checked before touching the database).</summary>
    public static bool IsWellFormed(string? code) =>
        code is { Length: Length } && code.All(c => Alphabet.Contains(c, StringComparison.Ordinal));
}
