using System.Security.Cryptography;
using System.Text;

namespace Identity.Application.Security;

/// <summary>Recovery codes of two-step verification (D-U5): ten codes <c>xxxx-xxxx</c> of a–z and 0–9, shown once.</summary>
public static class RecoveryCodes
{
    public const int Count = 10;
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    public static IReadOnlyList<string> Generate() =>
        Enumerable.Range(0, Count).Select(_ =>
        {
            var chars = RandomNumberGenerator.GetString(Alphabet, 8);
            return $"{chars[..4]}-{chars[4..]}";
        }).ToList();

    /// <summary>Case, spaces and the dash do not matter.</summary>
    public static string Normalize(string code) =>
        string.Concat(code.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToLowerInvariant();

    public static bool IsWellFormed(string code)
    {
        var normalized = Normalize(code);
        return normalized.Length == 8 && normalized.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c));
    }

    public static string Hash(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Normalize(code))));
}
