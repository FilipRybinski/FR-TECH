using Identity.Application.Security;
using Identity.Core.Entities;
using Microsoft.AspNetCore.Identity;

namespace Identity.Infrastructure.Security;

internal sealed class PasswordManager : IPasswordManager
{
    // Length of the part that describes the cost: marker, PRF, iteration count, salt length.
    private const int CostDescriptionLength = 13;

    // The parameters stored hashes are made with today, written out so that a later framework default does not
    // turn every stored password into an "old" one (such a hash is refused, see Verify).
    internal static PasswordHasher<_Identity> CurrentHasher() => new(Microsoft.Extensions.Options.Options.Create(
        new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3, IterationCount = 100_000 }));

    private readonly IPasswordHasher<_Identity> _passwordHasher;

    // Hash compared against when there is no stored hash, so that case costs one check at the current cost.
    // Created here, never lazily, so that the first request does not pay for it.
    private readonly string _dummyHash;
    private readonly byte[] _dummyDescription;
    private readonly int _dummyLength;

    public PasswordManager(IPasswordHasher<_Identity> passwordHasher)
    {
        _passwordHasher = passwordHasher;
        _dummyHash = passwordHasher.HashPassword(null!, Guid.NewGuid().ToString());
        var decoded = Decode(_dummyHash)!;
        _dummyLength = decoded.Length;
        _dummyDescription = decoded[..Math.Min(CostDescriptionLength, decoded.Length)];
    }

    public string Secure(string password) => _passwordHasher.HashPassword(null!, password);

    // Every call costs exactly one check at the current cost, whatever is stored. A hash with the current cost
    // description is checked; anything else (none, an old format, an unreadable value) is checked against the
    // dummy and fails, so an old format neither costs more nor gets a different answer. An account with an old
    // hash recovers access with the existing reset by e-mail, which stores the current format.
    public PasswordVerification Verify(string password, string? securedPassword)
    {
        if (securedPassword is null || !HasCurrentCost(securedPassword))
        {
            _passwordHasher.VerifyHashedPassword(null!, _dummyHash, password);
            return PasswordVerification.Failed;
        }

        return _passwordHasher.VerifyHashedPassword(null!, securedPassword, password) is
            PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded
            ? PasswordVerification.Success
            : PasswordVerification.Failed;
    }

    private bool HasCurrentCost(string securedPassword)
    {
        var decoded = Decode(securedPassword);
        return decoded is not null
            && decoded.Length == _dummyLength
            && decoded.AsSpan(0, Math.Min(CostDescriptionLength, decoded.Length)).SequenceEqual(_dummyDescription);
    }

    private static byte[]? Decode(string value)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
